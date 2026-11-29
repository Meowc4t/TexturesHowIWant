namespace BundlePatcher;

public sealed partial class MainForm
{
    private static readonly Color BgCanvas = Color.FromArgb(27, 28, 32);
    private static readonly Color BgCard = Color.FromArgb(37, 39, 46);
    private static readonly Color BgInput = Color.FromArgb(24, 25, 29);
    private static readonly Color BgButton = Color.FromArgb(50, 53, 63);
    private static readonly Color AccentTeal = Color.FromArgb(28, 178, 146);
    private static readonly Color TextPrimary = Color.FromArgb(238, 240, 245);
    private static readonly Color TextMuted = Color.FromArgb(160, 165, 178);
    private static readonly Color BorderSubtle = Color.FromArgb(55, 58, 68);

    private static Panel CreateCard(int x, int y, int w, int h, string title)
    {
        var panel = new Panel { Left = x, Top = y, Width = w, Height = h, BackColor = BgCard };
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderSubtle);
            e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        };
        panel.Controls.Add(new Label
        {
            Text = title,
            Left = 18,
            Top = 12,
            Width = w - 36,
            Height = 28,
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold)
        });
        return panel;
    }

    private static Label CreateMutedLabel(string text, int x, int y, int w, int height = 22) => new()
    {
        Text = text,
        Left = x,
        Top = y,
        Width = w,
        Height = height,
        ForeColor = TextMuted,
        Font = new Font("Segoe UI", 8.75f)
    };

    private static TextBox CreateDarkTextBox(int x, int y, int w, string text, string placeholder = "") => new()
    {
        Left = x,
        Top = y,
        Width = w,
        Text = text,
        PlaceholderText = placeholder,
        BackColor = BgInput,
        ForeColor = TextPrimary,
        BorderStyle = BorderStyle.FixedSingle
    };

    private static Button CreateFlatButton(string text, int x, int y, int w, int h, bool isPrimary = false)
    {
        var btn = new Button
        {
            Text = text,
            Left = x,
            Top = y,
            Width = w,
            Height = h,
            FlatStyle = FlatStyle.Flat,
            BackColor = isPrimary ? AccentTeal : BgButton,
            ForeColor = isPrimary ? Color.FromArgb(18, 22, 20) : TextPrimary,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 9.25f, isPrimary ? FontStyle.Bold : FontStyle.Regular)
        };
        btn.FlatAppearance.BorderColor = isPrimary ? AccentTeal : BorderSubtle;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }

    private static ToggleSwitch CreateToggleRow(Control parent, string labelText, int x, int y, int w, bool initialChecked)
    {
        var lbl = new Label
        {
            Text = labelText,
            Left = x,
            Top = y + 3,
            Width = w - 56,
            Height = 24,
            ForeColor = TextPrimary,
            Cursor = Cursors.Hand
        };
        var toggle = new ToggleSwitch { Left = x + w - 46, Top = y + 2, Checked = initialChecked };
        lbl.Click += (_, _) => { if (toggle.Enabled) toggle.Checked = !toggle.Checked; };
        parent.Controls.Add(lbl);
        parent.Controls.Add(toggle);
        return toggle;
    }
}
