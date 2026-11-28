using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AutoGameKit.Windows.Tests.TestWindows;

/// <summary>
/// A real top-level window on its own UI thread that paints a known pattern and records the input
/// it receives. Client area: <see cref="ClientSize"/> filled with <see cref="Background"/>, with a
/// <see cref="Marker"/> square at <see cref="MarkerBounds"/> (client coordinates of the window's own,
/// possibly DPI virtualized, space).
/// <para>
/// Optional: a DPI-unaware window (created on a thread switched to the unaware context, so Windows
/// scales it on displays above 100%), and a child panel (<see cref="ChildTitle"/>) that records its own
/// input with a "child " prefix.
/// </para>
/// </summary>
public sealed class TestWindow : IDisposable
{
    public static readonly Size ClientSize = new(400, 300);
    public static readonly Rectangle MarkerBounds = new(100, 50, 60, 40);
    public static readonly Color Marker = Color.FromArgb(255, 0, 0);

    /// <summary>Child panel bounds in the parent's client coordinates (no marker inside).</summary>
    public static readonly Rectangle ChildBounds = new(200, 120, 160, 100);
    public const string ChildTitle = "agk-child";

    private readonly Thread _thread;
    private readonly bool _dpiUnaware;
    private readonly bool _withChild;
    private readonly TaskCompletionSource<nint> _handle = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _painted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private RecordingForm? _form;

    static TestWindow()
    {
        // Capture works in physical pixels; without DPI awareness client rects would be scaled on
        // machines with display scaling != 100%. Must run before the first window of the process.
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
    }

    private TestWindow(string title, Color background, bool dpiUnaware, bool withChild)
    {
        Title = title;
        Background = background;
        _dpiUnaware = dpiUnaware;
        _withChild = withChild;
        _thread = new Thread(Run) { IsBackground = true, Name = $"TestWindow {title}" };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    /// <summary>Shows a new window and waits until it is created and painted once.</summary>
    /// <param name="dpiUnaware">Create the window DPI-unaware (Windows scales it when display scaling is not 100%).</param>
    /// <param name="withChild">Add the child panel.</param>
    public static async Task<TestWindow> StartAsync(string title, Color background, bool dpiUnaware = false, bool withChild = false)
    {
        TestWindow window = new(title, background, dpiUnaware, withChild);
        window._thread.Start();
        window.Handle = await window._handle.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await window._painted.Task.WaitAsync(TimeSpan.FromSeconds(30));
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
            if (_dpiUnaware)
                SetThreadDpiAwarenessContext(-1 /* DPI_AWARENESS_CONTEXT_UNAWARE */);
            _form = new RecordingForm(this, _withChild);
            _form.Shown += (_, _) => _handle.TrySetResult(_form.Handle);
            Application.Run(_form);
        }
        catch (Exception ex)
        {
            _handle.TrySetException(ex);
        }
    }

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    private sealed class RecordingForm : Form
    {
        private readonly TestWindow _owner;

        public RecordingForm(TestWindow owner, bool withChild)
        {
            _owner = owner;
            // Fixed pixel layout: no WinForms auto scaling, the window's own coordinates are the spec.
            AutoScaleMode = AutoScaleMode.None;
            Text = owner.Title;
            ClientSize = TestWindow.ClientSize;
            BackColor = owner.Background;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(50 + Random.Shared.Next(200), 50 + Random.Shared.Next(200));
            FormBorderStyle = FormBorderStyle.FixedSingle;
            ShowInTaskbar = true;
            KeyPreview = true;
            DoubleBuffered = true;
            if (withChild)
                Controls.Add(new RecordingPanel(owner));
        }

        protected override bool ShowWithoutActivation => true;

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using SolidBrush brush = new(TestWindow.Marker);
            e.Graphics.FillRectangle(brush, TestWindow.MarkerBounds);
            _owner._painted.TrySetResult();
        }

        protected override void OnMouseDown(MouseEventArgs e) => Record($"down {e.X},{e.Y}");

        protected override void OnMouseUp(MouseEventArgs e) => Record($"up {e.X},{e.Y}");

        protected override void OnKeyDown(KeyEventArgs e) => Record($"keydown {e.KeyCode}");

        protected override void OnKeyPress(KeyPressEventArgs e) => Record($"char {(int)e.KeyChar:X4}");

        private void Record(string text) => _owner.Events.Enqueue(text);
    }

    private sealed class RecordingPanel : Panel
    {
        private readonly TestWindow _owner;

        public RecordingPanel(TestWindow owner)
        {
            _owner = owner;
            Text = ChildTitle;
            Bounds = ChildBounds;
            BackColor = Color.FromArgb(0, 200, 200);
        }

        protected override void OnMouseDown(MouseEventArgs e) => _owner.Events.Enqueue($"child down {e.X},{e.Y}");

        protected override void OnMouseUp(MouseEventArgs e) => _owner.Events.Enqueue($"child up {e.X},{e.Y}");
    }
}
