namespace OnsoDb;

/// <summary>各画面で共通するコントロール生成・装飾のヘルパー。</summary>
internal static class UiControlHelpers
{
    public static void EnableDoubleBuffering(Control control)
    {
        typeof(Control)
            .GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(control, true);
    }

    public static void AddQuickLyricButton(Control parent, string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(3, 0, 0, 0) };
        StyleButton(button);
        button.Padding = new Padding(5, 0, 5, 0);
        button.Click += (_, _) => action();
        parent.Controls.Add(button);
    }

    public static void AddButton(Control parent, string text, Action action, bool primary = false)
    {
        var button = new Button { Text = text, AutoSize = true };
        StyleButton(button, primary);
        button.Click += (_, _) => action();
        parent.Controls.Add(button);
    }

    public static void StyleNavButton(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = UiTheme.ButtonBorder;
        button.FlatAppearance.MouseOverBackColor = UiTheme.ButtonHover;
        button.Margin = new Padding(0, 4, 0, 0);
    }

    public static void StyleButton(Button button, bool primary = false)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.ForeColor = UiTheme.TextPrimary;
        button.BackColor = primary ? UiTheme.PrimaryButtonBackground : UiTheme.ButtonBackground;
        button.Padding = new Padding(4, 1, 4, 1);
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = primary ? UiTheme.PrimaryButtonBorder : UiTheme.ButtonBorder;
        button.FlatAppearance.MouseOverBackColor = primary ? UiTheme.PrimaryButtonHover : UiTheme.ButtonHover;
        button.Cursor = Cursors.Hand;
    }

    public static void StyleInput(Control control)
    {
        control.BackColor = UiTheme.InputBackground;
        control.ForeColor = UiTheme.TextPrimary;
        switch (control)
        {
            case TextBox textBox:
                textBox.BorderStyle = BorderStyle.FixedSingle;
                break;
            case NumericUpDown numeric:
                numeric.BorderStyle = BorderStyle.FixedSingle;
                break;
            case ComboBox comboBox:
                comboBox.FlatStyle = FlatStyle.Flat;
                comboBox.DrawMode = DrawMode.OwnerDrawFixed;
                comboBox.DrawItem += (_, e) =>
                {
                    if (e.Index < 0)
                        return;
                    var selected = (e.State & DrawItemState.Selected) != 0;
                    using var bg = new SolidBrush(selected ? UiTheme.SelectionBackground : UiTheme.InputBackground);
                    e.Graphics.FillRectangle(bg, e.Bounds);
                    var text = comboBox.GetItemText(comboBox.Items[e.Index]);
                    TextRenderer.DrawText(
                        e.Graphics,
                        text,
                        comboBox.Font,
                        Rectangle.Inflate(e.Bounds, -3, 0),
                        UiTheme.TextPrimary,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                };
                break;
        }
    }

    public static void AddLabeledControl(Control parent, string text, Control control)
    {
        parent.Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = UiTheme.TextMuted, Padding = new Padding(6, 7, 0, 0) });
        parent.Controls.Add(control);
    }
}
