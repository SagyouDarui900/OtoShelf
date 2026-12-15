namespace OtoShelf;

internal static class UiTheme
{
    public static readonly Color AppBackground = Color.FromArgb(18, 20, 34);
    public static readonly Color NavBackground = Color.FromArgb(14, 15, 28);
    public static readonly Color SurfacePanel = Color.FromArgb(32, 34, 48);
    public static readonly Color SurfaceElevated = Color.FromArgb(44, 46, 62);
    public static readonly Color InputBackground = Color.FromArgb(24, 26, 40);

    public static readonly Color WaveformViewportBackground = Color.FromArgb(12, 14, 30);
    public static readonly Color WaveformCoreBackground = Color.FromArgb(14, 16, 34);
    public static readonly Color WaveformOverlapBackground = Color.FromArgb(28, 31, 50);
    public static readonly Color WaveformOutOfRangeBackground = Color.FromArgb(8, 9, 20);
    public static readonly Color WaveformBorder = Color.FromArgb(38, 41, 64);

    public static readonly Color ButtonBackground = Color.FromArgb(52, 55, 74);
    public static readonly Color ButtonHover = Color.FromArgb(68, 72, 96);
    public static readonly Color ButtonBorder = Color.FromArgb(78, 82, 108);
    public static readonly Color PrimaryButtonBackground = Color.FromArgb(52, 94, 152);
    public static readonly Color PrimaryButtonHover = Color.FromArgb(66, 112, 176);
    public static readonly Color PrimaryButtonBorder = Color.FromArgb(84, 130, 194);

    public static readonly Color NavActiveButton = Color.FromArgb(64, 72, 104);
    public static readonly Color NavInactiveButton = Color.FromArgb(38, 40, 58);

    public static readonly Color GridBackground = Color.FromArgb(16, 18, 34);
    public static readonly Color GridAlternateRow = Color.FromArgb(22, 24, 42);
    public static readonly Color GridHeaderBackground = Color.FromArgb(40, 42, 58);
    public static readonly Color GridLine = Color.FromArgb(54, 57, 78);
    public static readonly Color SelectionBackground = Color.FromArgb(58, 78, 120);

    public static readonly Color TextPrimary = Color.FromArgb(236, 238, 246);
    public static readonly Color TextMuted = Color.FromArgb(172, 176, 194);

    public const string UiFontFamilyName = "Yu Gothic UI";

    /// <summary>UIフォントの基本サイズ（pt）。設定で9〜14の範囲に変更できる。</summary>
    public static float BaseFontSize { get; private set; } = (float)OtoShelf.Models.AppSettings.DefaultUiFontSize;

    /// <summary>基本サイズを変更し、変更前のサイズを返す。範囲外はクランプする。</summary>
    public static float SetBaseFontSize(double size)
    {
        var previous = BaseFontSize;
        BaseFontSize = (float)(double.IsFinite(size)
            ? Math.Clamp(size, OtoShelf.Models.AppSettings.MinUiFontSize, OtoShelf.Models.AppSettings.MaxUiFontSize)
            : OtoShelf.Models.AppSettings.DefaultUiFontSize);
        return previous;
    }

    /// <summary>基本サイズに相対オフセットを加えたUIフォントを作る。既定サイズ9では従来の固定値と一致する。</summary>
    public static Font CreateFont(float sizeOffset = 0f, FontStyle style = FontStyle.Regular) =>
        new(UiFontFamilyName, Math.Max(6f, BaseFontSize + sizeOffset), style);

    /// <summary>
    /// 固定寸法をUIフォントサイズへ連動させる。基準寸法はフォント9pt時の値で、
    /// 倍率（フォントサイズ / 9）を掛ける。フォントサイズは設定範囲（9〜14）へ寄せ、
    /// 結果は基準寸法から基準寸法の2倍の範囲へ寄せる。フォント9では基準寸法と一致する。
    /// </summary>
    internal static int ScaleDimension(int baseDimension, double fontSize)
    {
        if (baseDimension <= 0)
            return baseDimension;
        var clampedFontSize = double.IsFinite(fontSize)
            ? Math.Clamp(fontSize, OtoShelf.Models.AppSettings.MinUiFontSize, OtoShelf.Models.AppSettings.MaxUiFontSize)
            : OtoShelf.Models.AppSettings.DefaultUiFontSize;
        var scaled = (int)Math.Round(
            baseDimension * clampedFontSize / OtoShelf.Models.AppSettings.DefaultUiFontSize,
            MidpointRounding.AwayFromZero);
        return Math.Clamp(scaled, baseDimension, baseDimension * 2);
    }

    internal const int MinScaledColumnWidth = 20;

    /// <summary>
    /// 列幅をUIフォントサイズへ連動させる。基準幅はフォント9pt時の幅で、
    /// 倍率（フォントサイズ / 9）を掛ける。フォントサイズは設定範囲（9〜14）へ寄せ、
    /// 結果は基準幅の0.5倍（最小20px）から2倍の範囲へ寄せる。
    /// </summary>
    internal static int ComputeScaledColumnWidth(int baseWidth, double fontSize)
    {
        var effectiveBase = Math.Max(1, baseWidth);
        var clampedFontSize = double.IsFinite(fontSize)
            ? Math.Clamp(fontSize, OtoShelf.Models.AppSettings.MinUiFontSize, OtoShelf.Models.AppSettings.MaxUiFontSize)
            : OtoShelf.Models.AppSettings.DefaultUiFontSize;
        var scaled = (int)Math.Round(
            effectiveBase * clampedFontSize / OtoShelf.Models.AppSettings.DefaultUiFontSize,
            MidpointRounding.AwayFromZero);
        var minWidth = Math.Max(MinScaledColumnWidth, (int)Math.Ceiling(effectiveBase * 0.5));
        var maxWidth = Math.Max(minWidth, effectiveBase * 2);
        return Math.Clamp(scaled, minWidth, maxWidth);
    }

    public static ToolStripRenderer CreateMenuRenderer() => new DarkToolStripRenderer();

    private sealed class DarkToolStripRenderer()
        : ToolStripProfessionalRenderer(new DarkColorTable())
    {
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = TextPrimary;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = TextPrimary;
            base.OnRenderArrow(e);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color MenuStripGradientBegin => SurfaceElevated;
        public override Color MenuStripGradientEnd => SurfaceElevated;
        public override Color MenuItemSelected => ButtonHover;
        public override Color MenuItemSelectedGradientBegin => ButtonHover;
        public override Color MenuItemSelectedGradientEnd => ButtonHover;
        public override Color MenuItemPressedGradientBegin => SurfacePanel;
        public override Color MenuItemPressedGradientEnd => SurfacePanel;
        public override Color MenuItemBorder => ButtonBorder;
        public override Color MenuBorder => GridLine;
        public override Color ToolStripDropDownBackground => SurfacePanel;
        public override Color ImageMarginGradientBegin => SurfacePanel;
        public override Color ImageMarginGradientMiddle => SurfacePanel;
        public override Color ImageMarginGradientEnd => SurfacePanel;
        public override Color SeparatorDark => GridLine;
        public override Color SeparatorLight => GridLine;
    }
}
