using System.Diagnostics;
using System.Reflection;

namespace OtoShelf;

/// <summary>バージョン、著作権、ライセンス、第三者表示を示すダイアログ。</summary>
internal sealed class AboutDialog : Form
{
    public const string RepositoryUrl = "https://github.com/SagyouDarui900/OtoShelf";

    public AboutDialog()
    {
        Text = "OtoShelf について";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(560, 520);
        Font = UiTheme.CreateFont();
        BackColor = UiTheme.AppBackground;
        ForeColor = UiTheme.TextPrimary;
        UiControlHelpers.ApplyAppIcon(this);

        var version = GetVersionText();
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(16)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var title = new Label
        {
            Text = $"OtoShelf  {version}",
            Font = UiTheme.CreateFont(5f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 4)
        };
        var description = new Label
        {
            Text = "歌唱音声から音素を切り出して管理するWindows向けツールです。\n"
                 + "日本語モーラ解析による歌詞割当、音素検索、DAWへのドラッグ&ドロップに対応しています。\n"
                 + "Copyright (c) 2026 🈂️行 / MIT License",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10)
        };

        var tabsPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };
        var tabBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            BackColor = UiTheme.AppBackground,
            Padding = new Padding(0, 0, 0, 6)
        };
        var licenseTabButton = new Button { Text = "ライセンス", AutoSize = true };
        var noticeTabButton = new Button { Text = "第三者表示", AutoSize = true };
        var licenseBox = CreateTextBox(ReadBundledText("LICENSE", FallbackLicenseText));
        var noticeBox = CreateTextBox(ReadBundledText("THIRD-PARTY-NOTICES.txt", FallbackThirdPartyText));
        noticeBox.Visible = false;

        void SwitchTab(bool showLicense)
        {
            licenseBox.Visible = showLicense;
            noticeBox.Visible = !showLicense;
            StyleTabButton(licenseTabButton, showLicense);
            StyleTabButton(noticeTabButton, !showLicense);
        }

        licenseTabButton.Click += (_, _) => SwitchTab(showLicense: true);
        noticeTabButton.Click += (_, _) => SwitchTab(showLicense: false);
        tabBar.Controls.Add(licenseTabButton);
        tabBar.Controls.Add(noticeTabButton);
        SwitchTab(showLicense: true);

        tabsPanel.Controls.Add(licenseBox);
        tabsPanel.Controls.Add(noticeBox);
        tabsPanel.Controls.Add(tabBar);

        var link = new LinkLabel
        {
            Text = RepositoryUrl,
            AutoSize = true,
            LinkColor = Color.FromArgb(120, 180, 255),
            ActiveLinkColor = Color.FromArgb(170, 210, 255),
            VisitedLinkColor = Color.FromArgb(150, 185, 240),
            Margin = new Padding(0, 10, 0, 10)
        };
        link.LinkClicked += (_, _) => OpenUrl(this, RepositoryUrl);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true
        };
        var closeButton = new Button { Text = "閉じる", AutoSize = true, DialogResult = DialogResult.OK };
        UiControlHelpers.StyleButton(closeButton, primary: true);
        var issuesButton = new Button { Text = "問題を報告", AutoSize = true };
        UiControlHelpers.StyleButton(issuesButton);
        issuesButton.Click += (_, _) => OpenUrl(this, ErrorReporting.RepositoryIssuesUrl);
        buttons.Controls.Add(closeButton);
        buttons.Controls.Add(issuesButton);

        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(description, 0, 1);
        layout.Controls.Add(tabsPanel, 0, 2);
        layout.Controls.Add(link, 0, 3);
        layout.Controls.Add(buttons, 0, 4);
        Controls.Add(layout);
        AcceptButton = closeButton;
        ownedFonts = [title.Font, licenseBox.Font, noticeBox.Font];
    }

    private readonly Font[] ownedFonts;

    protected override void Dispose(bool disposing)
    {
        var formFont = disposing ? Font : null;
        base.Dispose(disposing);
        if (disposing)
        {
            foreach (var font in ownedFonts)
                font.Dispose();
            formFont?.Dispose();
        }
    }

    private static void StyleTabButton(Button button, bool active)
    {
        UiControlHelpers.StyleButton(button, primary: false);
        button.BackColor = active ? UiTheme.NavActiveButton : UiTheme.ButtonBackground;
        button.Padding = new Padding(8, 2, 8, 2);
        UiControlHelpers.AttachButtonFocusBorder(
            button,
            active ? UiTheme.PrimaryButtonBorder : UiTheme.ButtonBorder);
    }

    private static TextBox CreateTextBox(string text) => new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Text = text,
        Font = UiTheme.CreateFont(-0.5f),
        BackColor = UiTheme.InputBackground,
        ForeColor = UiTheme.TextPrimary,
        BorderStyle = BorderStyle.FixedSingle
    };

    private static string GetVersionText()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plusIndex = informational.IndexOf('+');
            return "v" + (plusIndex >= 0 ? informational[..plusIndex] : informational);
        }

        var version = assembly.GetName().Version;
        return version is null ? string.Empty : $"v{version.Major}.{version.Minor}.{version.Build}";
    }

    private static string ReadBundledText(string fileName, string fallback)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, fileName);
            if (File.Exists(path))
                return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("about", ex, $"{fileName} を読み込めませんでした");
        }
        return fallback;
    }

    private static void OpenUrl(IWin32Window? owner, string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ErrorReporting.ShowError(owner, "ブラウザを開けませんでした", ex);
        }
    }

    private const string FallbackLicenseText =
        "MIT License\n\n" +
        "Copyright (c) 2026 🈂️行\n\n" +
        "Permission is hereby granted, free of charge, to any person obtaining a copy " +
        "of this software and associated documentation files (the \"Software\"), to deal " +
        "in the Software without restriction, including without limitation the rights " +
        "to use, copy, modify, merge, publish, distribute, sublicense, and/or sell " +
        "copies of the Software, and to permit persons to whom the Software is " +
        "furnished to do so, subject to the following conditions:\n\n" +
        "The above copyright notice and this permission notice shall be included in all " +
        "copies or substantial portions of the Software.\n\n" +
        "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR " +
        "IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, " +
        "FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE " +
        "AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER " +
        "LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, " +
        "OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE " +
        "SOFTWARE.";

    private const string FallbackThirdPartyText =
        "OtoShelf は次の第三者ソフトウェアを使用しています。\n\n" +
        "- NAudio 2.2.1 (MIT License)\n" +
        "- .NET Runtime (MIT License)\n\n" +
        "各ライセンスの全文は、配布ZIPに同梱の THIRD-PARTY-NOTICES.txt を参照してください。";
}
