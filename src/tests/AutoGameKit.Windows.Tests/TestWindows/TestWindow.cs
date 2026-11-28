using System.Collections.Concurrent;
using System.Drawing;
using System.Windows.Forms;

namespace AutoGameKit.Windows.Tests.TestWindows;

/// <summary>
/// A real top-level window on its own UI thread that paints a known pattern and records the input
/// it receives. Client area: <see cref="ClientSize"/> filled with <see cref="Background"/>, with a
/// <see cref="Marker"/> square at <see cref="MarkerBounds"/>.
/// </summary>
public sealed class TestWindow : IDisposable
{
    public static readonly Size ClientSize = new(400, 300);
    public static readonly Rectangle MarkerBounds = new(100, 50, 60, 40);
    public static readonly Color Marker = Color.FromArgb(255, 0, 0);

    private readonly Thread _thread;
    private readonly TaskCompletionSource<nint> _handle = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private RecordingForm? _form;

    static TestWindow()
    {
        // Capture works in physical pixels; without DPI awareness client rects would be scaled on
        // machines with display scaling != 100%. Must run before the first window of the process.
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
    }

    private TestWindow(string title, Color background)
    {
        Title = title;
        Background = background;
        _thread = new Thread(Run) { IsBackground = true, Name = $"TestWindow {title}" };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    /// <summary>Shows a new window and waits until it is created and painted.</summary>
    public static async Task<TestWindow> StartAsync(string title, Color background)
    {
        TestWindow window = new(title, background);
        window._thread.Start();
        window.Handle = await window._handle.Task.WaitAsync(TimeSpan.FromSeconds(30));
        // Give the window time to paint before it is captured.
        await Task.Delay(300);
        return window;
    }

    public string Title { get; }

    public Color Background { get; }

    public nint Handle { get; private set; }

    public ConcurrentQueue<string> Events { get; } = new();

    /// <summary>Waits until an event matching <paramref name="predicate"/> was recorded.</summary>
    public async Task<string> WaitEventAsync(Func<string, bool> predicate, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (true)
        {
            string? match = Events.FirstOrDefault(predicate);
            if (match is not null)
                return match;
            if (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                throw new TimeoutException($"Expected event not received. Events: [{string.Join("; ", Events)}]");
            try
            {
                await Task.Delay(20, timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Loop once more: check the queue a last time, then report what arrived.
            }
        }
    }

    public void Dispose()
    {
        RecordingForm? form = _form;
        if (form is not null && form.IsHandleCreated)
            form.BeginInvoke(form.Close);
        _thread.Join(TimeSpan.FromSeconds(10));
    }

    private void Run()
    {
        try
        {
            _form = new RecordingForm(this);
            _form.Shown += (_, _) => _handle.TrySetResult(_form.Handle);
            Application.Run(_form);
        }
        catch (Exception ex)
        {
            _handle.TrySetException(ex);
        }
    }

    private sealed class RecordingForm : Form
    {
        private readonly TestWindow _owner;

        public RecordingForm(TestWindow owner)
        {
            _owner = owner;
            Text = owner.Title;
            ClientSize = TestWindow.ClientSize;
            BackColor = owner.Background;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(50 + Random.Shared.Next(200), 50 + Random.Shared.Next(200));
            FormBorderStyle = FormBorderStyle.FixedSingle;
            ShowInTaskbar = true;
            KeyPreview = true;
            DoubleBuffered = true;
        }

        protected override bool ShowWithoutActivation => true;

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using SolidBrush brush = new(TestWindow.Marker);
            e.Graphics.FillRectangle(brush, TestWindow.MarkerBounds);
        }

        protected override void OnMouseDown(MouseEventArgs e) => Record($"down {e.X},{e.Y}");

        protected override void OnMouseUp(MouseEventArgs e) => Record($"up {e.X},{e.Y}");

        protected override void OnKeyDown(KeyEventArgs e) => Record($"keydown {e.KeyCode}");

        protected override void OnKeyPress(KeyPressEventArgs e) => Record($"char {(int)e.KeyChar:X4}");

        private void Record(string text) => _owner.Events.Enqueue(text);
    }
}
