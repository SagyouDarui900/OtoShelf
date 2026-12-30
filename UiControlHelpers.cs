using OtoShelf.Models;

namespace OtoShelf;

/// <summary>ファイルダイアログで記憶するフォルダーの用途。</summary>
internal enum DialogDirectoryKind
{
    Project,
    Audio,
    Icon,
    Export
}

/// <summary>各画面で共通するコントロール生成・装飾のヘルパー。</summary>
internal static class UiControlHelpers
{
    private static Icon? cachedAppIcon;
    private static bool appIconResolved;
    // 埋め込み ICO から作った Icon は、元のストリームをアプリ終了まで保持する。
    private static MemoryStream? embeddedAppIconStream;

    /// <summary>実行ファイルのアイコンをフォームへ設定する。取得できない場合は何もしない。</summary>
    public static void ApplyAppIcon(Form form)
    {
        if (!appIconResolved)
        {
            appIconResolved = true;
            cachedAppIcon = LoadEmbeddedAppIcon() ?? LoadAssociatedAppIcon();
        }

        if (cachedAppIcon is not null)
            form.Icon = cachedAppIcon;
    }

    /// <summary>
    /// 埋め込みリソース（OtoShelf.csproj の EmbeddedResource）からアイコンを読み込む。
    /// ExtractAssociatedIcon は単一ファイル exe や PNG 圧縮フレームで汎用アイコンを
    /// 返す場合があるため、埋め込みリソースを先に試す。
    /// </summary>
    private static Icon? LoadEmbeddedAppIcon()
    {
        try
        {
            using var stream = typeof(UiControlHelpers).Assembly.GetManifestResourceStream("OtoShelf.Assets.OtoShelf.ico");
            if (stream is null)
                return null;
            embeddedAppIconStream = new MemoryStream();
            stream.CopyTo(embeddedAppIconStream);
            embeddedAppIconStream.Position = 0;
            return new Icon(embeddedAppIconStream);
        }
        catch (Exception ex)
        {
            AppLog.Write(AppLogCategories.UiControlHelpersApplyAppIcon, ex);
            embeddedAppIconStream?.Dispose();
            embeddedAppIconStream = null;
            return null;
        }
    }

    private static Icon? LoadAssociatedAppIcon()
    {
        try
        {
            return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch (Exception ex)
        {
            AppLog.Write(AppLogCategories.UiControlHelpersApplyAppIcon, ex);
            return null;
        }
    }

    /// <summary>ファイルダイアログの InitialDirectory に使える、存在するフォルダーを返す。存在しない場合は null。</summary>
    public static string? GetDialogInitialDirectory(AppSettings settings, DialogDirectoryKind kind)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var directory = kind switch
        {
            DialogDirectoryKind.Project => settings.LastProjectDirectory,
            DialogDirectoryKind.Audio => settings.LastAudioDirectory,
            DialogDirectoryKind.Icon => settings.LastIconDirectory,
            DialogDirectoryKind.Export => settings.LastExportDirectory,
            _ => null
        };
        return GetExistingDirectory(directory);
    }

    /// <summary>存在するフォルダーだけを返す。存在しない・空の場合は null。</summary>
    internal static string? GetExistingDirectory(string? directory) =>
        !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory) ? directory : null;

    /// <summary>
    /// ダイアログで選んだパスからフォルダーを取り出し、用途別の記憶へ保存する。
    /// 既に同じフォルダーが記憶されている場合は何もしない。保存に失敗してもログだけに留める。
    /// </summary>
    public static void RememberDialogDirectoryAndSave(AppSettings settings, DialogDirectoryKind kind, string? selectedPath)
    {
        if (!RememberDialogDirectory(settings, kind, selectedPath))
            return;
        SaveSettingsQuietly(settings);
    }

    /// <summary>ダイアログで選んだパスからフォルダーを取り出し、用途別の記憶へ保存する。値が変わった場合に true を返す。設定ファイルへの保存はしない。</summary>
    internal static bool RememberDialogDirectory(AppSettings settings, DialogDirectoryKind kind, string? selectedPath)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(selectedPath))
            return false;

        string? directory;
        try
        {
            var fullPath = Path.GetFullPath(selectedPath);
            directory = Directory.Exists(fullPath) ? fullPath : Path.GetDirectoryName(fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return false;

        var current = kind switch
        {
            DialogDirectoryKind.Project => settings.LastProjectDirectory,
            DialogDirectoryKind.Audio => settings.LastAudioDirectory,
            DialogDirectoryKind.Icon => settings.LastIconDirectory,
            DialogDirectoryKind.Export => settings.LastExportDirectory,
            _ => null
        };
        if (string.Equals(current, directory, StringComparison.OrdinalIgnoreCase))
            return false;

        switch (kind)
        {
            case DialogDirectoryKind.Project:
                settings.LastProjectDirectory = directory;
                break;
            case DialogDirectoryKind.Audio:
                settings.LastAudioDirectory = directory;
                break;
            case DialogDirectoryKind.Icon:
                settings.LastIconDirectory = directory;
                break;
            case DialogDirectoryKind.Export:
                settings.LastExportDirectory = directory;
                break;
        }
        return true;
    }

    /// <summary>設定ファイルを保存する。失敗した場合はログだけに留め、呼び出し側へ例外を投げない。</summary>
    internal static void SaveSettingsQuietly(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        try
        {
            AppSettingsStore.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            AppLog.Write(AppLogCategories.AppSettingsStoreSave, ex);
        }
    }

    /// <summary>
    /// 処理を対象コントロールのUIスレッドへ送る。
    /// 破棄済み・破棄中・ハンドル未作成の場合は何もしない。
    /// BeginInvoke が InvalidOperationException または ObjectDisposedException
    /// を投げた場合はログへ記録して握りつぶす（破棄との競合で投げられる）。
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
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            AppLog.Write(AppLogCategories.UiPost, ex, "UIスレッドへ処理を送れませんでした");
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

    private const int WmSetRedraw = 0x000B;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>描画更新（WM_SETREDRAW）を一時停止する。画面切替時のちらつき防止に使う。</summary>
    public static void SuspendDrawing(Control control)
    {
        if (!Application.MessageLoop || control.IsDisposed || !control.IsHandleCreated)
            return;
        _ = SendMessage(control.Handle, WmSetRedraw, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>描画更新（WM_SETREDRAW）を再開し、1回だけ再描画する。</summary>
    public static void ResumeDrawing(Control control)
    {
        if (!Application.MessageLoop || control.IsDisposed || !control.IsHandleCreated)
            return;
        _ = SendMessage(control.Handle, WmSetRedraw, new IntPtr(1), IntPtr.Zero);
        control.Invalidate(invalidateChildren: true);
        control.Update();
    }

    public static void AddQuickLyricButton(Control parent, string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(2, 0, 0, 0) };
        StyleButton(button);
        // 記号中心の小ボタンであるため横余白だけ狭める。最小高さは StyleButton と共通である。
        button.Padding = new Padding(6, 4, 6, 4);
        button.Click += (_, _) => action();
        parent.Controls.Add(button);
    }

    public static void AddButton(Control parent, string text, Action action, bool primary = false)
    {
        var button = new Button { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(2, 1, 2, 1) };
        StyleButton(button, primary);
        button.Click += (_, _) => action();
        parent.Controls.Add(button);
    }

    // ボタンごとのフォーカス表示状態。通常時の枠色とナビのアクティブ状態を持つ。
    // ボタンが破棄されれば項目も回収される。
    private sealed class ButtonFocusState
    {
        public Color NormalBorderColor;
        public bool NavActive;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Button, ButtonFocusState> ButtonStates = new();

    /// <summary>
    /// ボタンへフォーカス時の枠色変更を付ける。枠の太さは常に2pxとし、
    /// フォーカス中は枠色だけを <see cref="UiTheme.FocusBorderColor"/> へ変える。
    /// 太さを切り替えると AutoSize の推奨サイズが変わり、フォーカス移動のたびに
    /// ボタンと後続コントロールがずれるため、太さは固定する。
    /// 再度呼んでもハンドラーは二重にならない。
    /// </summary>
    internal static void AttachButtonFocusBorder(Button button, Color normalBorderColor)
    {
        ArgumentNullException.ThrowIfNull(button);
        var state = ButtonStates.GetOrCreateValue(button);
        state.NormalBorderColor = normalBorderColor;
        button.GotFocus -= OnButtonGotFocus;
        button.GotFocus += OnButtonGotFocus;
        button.LostFocus -= OnButtonLostFocus;
        button.LostFocus += OnButtonLostFocus;
        button.FlatAppearance.BorderSize = 2;
        if (!button.Focused)
            button.FlatAppearance.BorderColor = normalBorderColor;
    }

    internal static void OnButtonGotFocus(object? sender, EventArgs e)
    {
        if (sender is not Button button)
            return;
        button.FlatAppearance.BorderColor = UiTheme.FocusBorderColor;
    }

    internal static void OnButtonLostFocus(object? sender, EventArgs e)
    {
        if (sender is not Button button)
            return;
        button.FlatAppearance.BorderColor = ButtonStates.TryGetValue(button, out var state)
            ? state.NormalBorderColor
            : UiTheme.ButtonBorder;
    }

    public static void StyleNavButton(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.MouseOverBackColor = UiTheme.ButtonHover;
        button.Margin = new Padding(0, 4, 0, 0);
        AttachButtonFocusBorder(button, UiTheme.ButtonBorder);
        button.Paint -= OnNavButtonPaint;
        button.Paint += OnNavButtonPaint;
    }

    /// <summary>
    /// ナビボタンのアクティブ表示を設定する。背景色に加えて左端のアクセントバーと
    /// 太字テキストで示し、色だけに依存しない判別にする。
    /// </summary>
    internal static void SetNavButtonActive(Button button, bool active)
    {
        ArgumentNullException.ThrowIfNull(button);
        var state = ButtonStates.GetOrCreateValue(button);
        state.NavActive = active;
        button.BackColor = active ? UiTheme.NavActiveButton : UiTheme.NavInactiveButton;

        var isBold = (button.Font.Style & FontStyle.Bold) != 0;
        if (isBold != active)
        {
            var oldFont = button.Font;
            var parentFont = button.Parent?.Font;
            var style = active ? oldFont.Style | FontStyle.Bold : oldFont.Style & ~FontStyle.Bold;
            button.Font = new Font(oldFont.FontFamily, oldFont.Size, style, oldFont.Unit);
            // 親と共有するフォントとシステムフォントは破棄しない。
            if (!oldFont.IsSystemFont && !ReferenceEquals(oldFont, parentFont))
                oldFont.Dispose();
        }

        button.Invalidate();
    }

    internal static void OnNavButtonPaint(object? sender, PaintEventArgs e)
    {
        if (sender is not Button button
            || !ButtonStates.TryGetValue(button, out var state)
            || !state.NavActive)
            return;

        using var brush = new SolidBrush(UiTheme.NavAccentColor);
        e.Graphics.FillRectangle(brush, 0, 0, 3, button.Height);
    }

    public static void StyleButton(Button button, bool primary = false)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.ForeColor = UiTheme.TextPrimary;
        button.BackColor = primary ? UiTheme.PrimaryButtonBackground : UiTheme.ButtonBackground;
        button.Padding = new Padding(10, 4, 10, 4);
        button.FlatAppearance.MouseOverBackColor = primary ? UiTheme.PrimaryButtonHover : UiTheme.ButtonHover;
        button.Cursor = Cursors.Hand;
        ApplyButtonMinimumSize(button);
        button.FontChanged -= OnButtonFontChanged;
        button.FontChanged += OnButtonFontChanged;
        AttachButtonFocusBorder(button, primary ? UiTheme.PrimaryButtonBorder : UiTheme.ButtonBorder);
    }

    private static void OnButtonFontChanged(object? sender, EventArgs e)
    {
        if (sender is Button button)
            ApplyButtonMinimumSize(button);
    }

    /// <summary>
    /// ボタンの最小寸法をUIフォントサイズへ連動させる（基準は幅36px・高さ28px）。
    /// ラベルが短いボタンでも押しやすい大きさを保つ。
    /// </summary>
    internal static void ApplyButtonMinimumSize(Button button)
    {
        var fontSize = button.Font?.Size ?? UiTheme.BaseFontSize;
        button.MinimumSize = new Size(
            UiTheme.ScaleDimension(36, fontSize),
            UiTheme.ScaleDimension(28, fontSize));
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
                // 静的ハンドラーを外してから付けるため、再度呼んでも二重にならない。
                comboBox.DrawItem -= OnComboBoxDrawItem;
                comboBox.DrawItem += OnComboBoxDrawItem;
                break;
        }
    }

    internal static void OnComboBoxDrawItem(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ComboBox comboBox || e.Index < 0 || e.Index >= comboBox.Items.Count)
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
    }

    public static void AddLabeledControl(Control parent, string text, Control control)
    {
        control.Margin = new Padding(2, 0, 4, 0);
        control.Anchor = AnchorStyles.Left;
        parent.Controls.Add(new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(4, 0, 0, 0),
            Padding = Padding.Empty,
            TextAlign = ContentAlignment.MiddleLeft
        });
        parent.Controls.Add(control);
    }
}
