using System.Diagnostics;
using System.Reflection;

namespace OnsoDb;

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
        Font = new Font("Yu Gothic UI", 9F);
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
            Font = new Font("Yu Gothic UI", 14F, FontStyle.Bold),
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

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(CreateTextPage("ライセンス", ReadBundledText("LICENSE", FallbackLicenseText)));
        tabs.TabPages.Add(CreateTextPage("第三者表示", ReadBundledText("THIRD-PARTY-NOTICES.txt", FallbackThirdPartyText)));

        var link = new LinkLabel
        {
            Text = RepositoryUrl,
            AutoSize = true,
            Margin = new Padding(0, 10, 0, 10)
        };
        link.LinkClicked += (_, _) => OpenUrl(RepositoryUrl);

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
        issuesButton.Click += (_, _) => OpenUrl(ErrorReporting.RepositoryIssuesUrl);
        buttons.Controls.Add(closeButton);
        buttons.Controls.Add(issuesButton);

        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(description, 0, 1);
        layout.Controls.Add(tabs, 0, 2);
        layout.Controls.Add(link, 0, 3);
        layout.Controls.Add(buttons, 0, 4);
        Controls.Add(layout);
        AcceptButton = closeButton;
    }

    private static TabPage CreateTextPage(string title, string text)
    {
        var page = new TabPage(title) { BackColor = UiTheme.AppBackground };
        var box = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Text = text,
            Font = new Font("Yu Gothic UI", 8.5F),
            BackColor = UiTheme.InputBackground,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };
        page.Controls.Add(box);
        return page;
    }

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

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ErrorReporting.ShowError(null, "ブラウザを開けませんでした", ex);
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
