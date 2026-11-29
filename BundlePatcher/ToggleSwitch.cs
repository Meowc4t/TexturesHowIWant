using System.Drawing.Drawing2D;

namespace BundlePatcher;

public sealed class ToggleSwitch : Control
{
    private bool _checked;

    public event EventHandler? CheckedChanged;

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public ToggleSwitch()
    {
        Size = new Size(44, 22);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (Enabled) Checked = !Checked;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var trackRect = new Rectangle(1, 1, Width - 3, Height - 3);
        int radius = trackRect.Height;

        Color trackColor = !Enabled
            ? Color.FromArgb(55, 58, 66)
            : _checked ? Color.FromArgb(28, 178, 146) : Color.FromArgb(72, 76, 88);

        using var path = new GraphicsPath();
        path.AddArc(trackRect.X, trackRect.Y, radius, radius, 90, 180);
        path.AddArc(trackRect.Right - radius, trackRect.Y, radius, radius, 270, 180);
        path.CloseFigure();

        using var trackBrush = new SolidBrush(trackColor);
        e.Graphics.FillPath(trackBrush, path);

        int knobSize = Height - 6;
        int knobX = _checked ? Width - knobSize - 4 : 3;
        Color knobColor = Enabled ? Color.White : Color.FromArgb(140, 145, 155);
        using var knobBrush = new SolidBrush(knobColor);
        e.Graphics.FillEllipse(knobBrush, knobX, 3, knobSize, knobSize);
    }
}
