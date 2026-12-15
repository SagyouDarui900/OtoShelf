namespace OtoShelf;

/// <summary>各画面で共通するコントロール生成・装飾のヘルパー。</summary>
internal static class UiControlHelpers
{
    private static Icon? cachedAppIcon;
    private static bool appIconResolved;

    /// <summary>実行ファイルのアイコンをフォームへ設定する。取得できない場合は何もしない。</summary>
    public static void ApplyAppIcon(Form form)
    {
        if (!appIconResolved)
        {
            appIconResolved = true;
            try
            {
                cachedAppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch (Exception ex)
            {
                AppLog.Write("UiControlHelpers.ApplyAppIcon", ex);
                cachedAppIcon = null;
            }
        }

        if (cachedAppIcon is not null)
            form.Icon = cachedAppIcon;
    }

    /// <summary>
    /// 処理を対象コントロールのUIスレッドへ送る。
    /// 破棄済み・破棄中・ハンドル未作成の場合は何もしない。
    /// BeginInvoke が InvalidOperationException を投げた場合はログへ記録して握りつぶす。
    /// </summary>
    public static void PostToUi(Control control, Action action)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(action);
        if (control.IsDisposed || control.Disposing || !control.IsHandleCreated)
            return;

        try
        {
            control.BeginInvoke(action);
        }
        catch (InvalidOperationException ex)
        {
            AppLog.Write("ui-post", ex, "UIスレッドへ処理を送れませんでした");
        }
    }

    /// <summary>
    /// UIフォント（Yu Gothic UI）を持つコントロールのサイズを差分だけ更新し、
    /// スタイルは保持する。明示フォントを持たないコントロールは親のフォントに
    /// 追従するため、フォーム自体のフォント更新で反映される。
    /// </summary>
    public static void ApplyUiFontSizeDelta(Control root, float sizeDelta)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (Math.Abs(sizeDelta) < 0.01f)
            return;

        foreach (var control in EnumerateSelfAndDescendants(root))
        {
            var font = control.Font;
            if (font is null || !string.Equals(font.FontFamily.Name, UiTheme.UiFontFamilyName, StringComparison.OrdinalIgnoreCase))
                continue;

            // 明示フォントを持たないコントロールは親のフォント（同一インスタンス）を
            // 返すため、親側の更新で追従する。ここでは明示フォントだけを更新する。
            if (!ReferenceEquals(control, root) && control.Parent is not null && ReferenceEquals(font, control.Parent.Font))
                continue;

            var newSize = Math.Max(6f, font.Size + sizeDelta);
            if (Math.Abs(newSize - font.Size) < 0.01f)
                continue;

            var oldFont = control.Font;
            control.Font = new Font(UiTheme.UiFontFamilyName, newSize, oldFont.Style, oldFont.Unit);
            // システムフォントは共有資源のため破棄しない。
            if (!oldFont.IsSystemFont)
                oldFont.Dispose();
        }
    }

    private static IEnumerable<Control> EnumerateSelfAndDescendants(Control root)
    {
        yield return root;
        foreach (Control child in root.Controls)
        {
            foreach (var descendant in EnumerateSelfAndDescendants(child))
                yield return descendant;
        }
    }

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
