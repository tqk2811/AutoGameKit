using System.Drawing;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;

namespace AutoGameKit.Vision;

public sealed partial class TemplateStore
{
    /// <summary>
    /// One template file: its original image plus a bounded LRU of derived copies (resized and/or grayscale).
    /// All state changes happen under <see cref="_lock"/>; images leave the cache by dropping the store's
    /// reference, so searches still holding a lease keep using them safely.
    /// </summary>
    private sealed class TemplateEntry
    {
        private readonly object _lock = new();
        private readonly string _fullPath;
        private readonly int _maxVariants;
        private readonly LinkedList<(VariantKey Key, CachedImage Image)> _lru = new();
        private readonly Dictionary<VariantKey, LinkedListNode<(VariantKey Key, CachedImage Image)>> _variants = [];
        private CachedImage? _original;
        private int _neededVariants;
        private bool _closed;

        public TemplateEntry(string fullPath, int maxVariants)
        {
            _fullPath = fullPath;
            _maxVariants = maxVariants;
        }

        /// <summary>Original size, loading the file when needed; null when the entry was closed meanwhile.</summary>
        public Size? TryGetSize()
        {
            lock (_lock)
                return _closed ? null : LoadOriginal().Image.Size;
        }

        /// <summary>
        /// Lease on the image at <paramref name="key"/>; null when the entry was closed meanwhile.
        /// The entry keeps at least <paramref name="variantsNeeded"/> copies (the most any caller asked for so far),
        /// even above the configured limit: a search using more sizes than the limit would otherwise evict its own copies.
        /// </summary>
        public TemplateLease? TryAcquire(VariantKey key, int variantsNeeded)
        {
            lock (_lock)
            {
                if (_closed)
                    return null;
                _neededVariants = Math.Max(_neededVariants, variantsNeeded);
                int limit = Math.Max(_maxVariants, _neededVariants);
                CachedImage original = LoadOriginal();
                if (!key.Gray && key.Size == original.Image.Size)
                    return new TemplateLease(original);

                if (_variants.TryGetValue(key, out LinkedListNode<(VariantKey Key, CachedImage Image)>? node))
                {
                    _lru.Remove(node);
                    _lru.AddFirst(node);
                    return new TemplateLease(node.Value.Image);
                }

                CachedImage created = new(CreateVariant((Image<Bgr, byte>)original.Image, key));
                _variants[key] = _lru.AddFirst((key, created));
                while (_lru.Count > limit)
                {
                    LinkedListNode<(VariantKey Key, CachedImage Image)> last = _lru.Last!;
                    _lru.RemoveLast();
                    _variants.Remove(last.Value.Key);
                    last.Value.Image.Release();
                }
                // Take the lease before a later eviction could drop the store's reference.
                return new TemplateLease(created);
            }
        }

        /// <summary>Number of cached derived copies (tests).</summary>
        public int VariantCount
        {
            get
            {
                lock (_lock)
                    return _lru.Count;
            }
        }

        /// <summary>Drops the store's references; images still leased are disposed when their leases end.</summary>
        public void Close()
        {
            lock (_lock)
            {
                if (_closed)
                    return;
                _closed = true;
                foreach ((VariantKey _, CachedImage image) in _lru)
                    image.Release();
                _lru.Clear();
                _variants.Clear();
                _original?.Release();
                _original = null;
            }
        }

        /// <summary>Loads the original once; a failed load is not cached, so the next call retries.</summary>
        private CachedImage LoadOriginal() => _original ??= new CachedImage(LoadImage(_fullPath));

        private static CvArray<byte> CreateVariant(Image<Bgr, byte> original, VariantKey key)
        {
            bool resize = key.Size != original.Size;
            if (!key.Gray)
                return original.Resize(key.Size.Width, key.Size.Height, Inter.Area);
            using Image<Gray, byte> gray = original.Convert<Gray, byte>();
            return resize ? gray.Resize(key.Size.Width, key.Size.Height, Inter.Area) : gray.Clone();
        }
    }

    /// <summary>Identifies a derived copy of a template.</summary>
    internal readonly record struct VariantKey(Size Size, bool Gray);
}
