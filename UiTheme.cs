namespace OtoShelf;

internal enum AppThemeMode
{
    Dark,
    LightOrange
}

internal static class UiTheme
{
    public const string DarkThemeId = "Dark";
    public const string LightOrangeThemeId = "LightOrange";

    public static AppThemeMode CurrentMode { get; private set; } = AppThemeMode.Dark;

    public static Color AppBackground { get; private set; } = Color.FromArgb(18, 20, 34);
    public static Color NavBackground { get; private set; } = Color.FromArgb(14, 15, 28);
    public static Color SurfacePanel { get; private set; } = Color.FromArgb(32, 34, 48);
    public static Color SurfaceElevated { get; private set; } = Color.FromArgb(44, 46, 62);
    public static Color InputBackground { get; private set; } = Color.FromArgb(24, 26, 40);

    public static Color WaveformViewportBackground { get; private set; } = Color.FromArgb(12, 14, 30);
    public static Color WaveformCoreBackground { get; private set; } = Color.FromArgb(14, 16, 34);
    public static Color WaveformOverlapBackground { get; private set; } = Color.FromArgb(28, 31, 50);
    public static Color WaveformOutOfRangeBackground { get; private set; } = Color.FromArgb(8, 9, 20);
    public static Color WaveformBorder { get; private set; } = Color.FromArgb(38, 41, 64);

    public static Color ButtonBackground { get; private set; } = Color.FromArgb(52, 55, 74);
    public static Color ButtonHover { get; private set; } = Color.FromArgb(68, 72, 96);
    public static Color ButtonBorder { get; private set; } = Color.FromArgb(78, 82, 108);
    public static Color PrimaryButtonBackground { get; private set; } = Color.FromArgb(52, 94, 152);
    public static Color PrimaryButtonHover { get; private set; } = Color.FromArgb(66, 112, 176);
    public static Color PrimaryButtonBorder { get; private set; } = Color.FromArgb(84, 130, 194);

    public static Color NavActiveButton { get; private set; } = Color.FromArgb(64, 72, 104);
    public static Color NavInactiveButton { get; private set; } = Color.FromArgb(38, 40, 58);

    /// <summary>アクティブナビボタンの左端アクセントバー色。</summary>
    public static Color NavAccentColor { get; private set; } = PrimaryButtonBorder;

    /// <summary>フォーカス時の枠色。通常の枠色より明るく（または鮮やかに）し、対比を強める。</summary>
    public static Color FocusBorderColor { get; private set; } = Color.FromArgb(150, 200, 255);

    public static Color GridBackground { get; private set; } = Color.FromArgb(16, 18, 34);
    public static Color GridAlternateRow { get; private set; } = Color.FromArgb(22, 24, 42);
    public static Color GridHeaderBackground { get; private set; } = Color.FromArgb(40, 42, 58);
    public static Color GridLine { get; private set; } = Color.FromArgb(54, 57, 78);
    public static Color SelectionBackground { get; private set; } = Color.FromArgb(58, 78, 120);

    /// <summary>フォーカスを失ったコントロールの選択背景色。操作対象でないことを色で示す。</summary>
    public static Color InactiveSelectionBackground { get; private set; } = Color.FromArgb(46, 48, 66);

    /// <summary>選択背景色をフォーカス有無で使い分ける。</summary>
    internal static Color GetSelectionBackground(bool hasFocus) =>
        hasFocus ? SelectionBackground : InactiveSelectionBackground;

    public static Color TextPrimary { get; private set; } = Color.FromArgb(236, 238, 246);
    public static Color TextMuted { get; private set; } = Color.FromArgb(172, 176, 194);

    // 波形・ピッチ描画の色。WaveformPanel と AudioPitchPreviewPanel で役割が重なる色は
    // ここへ集約し、両画面で同じ値を使う。
    public static Color WaveformLineColor { get; private set; } = Color.FromArgb(46, 152, 224);
    public static Color WaveformLineFaintColor { get; private set; } = Color.FromArgb(115, 46, 152, 224);
    public static Color WaveformCenterLineColor { get; private set; } = Color.FromArgb(65, 255, 255, 255);
    public static Color WaveformBoundaryColor { get; private set; } = Color.FromArgb(48, 52, 76);
    public static Color WaveformRowSeparatorColor { get; private set; } = Color.FromArgb(24, 26, 46);
    public static Color WaveformSelectionFillColor { get; private set; } = Color.FromArgb(78, 95, 175, 255);
    public static Color WaveformSelectionEdgeColor { get; private set; } = Color.FromArgb(240, 248, 255);
    public static Color WaveformSelectionBadgeBackground { get; private set; } = Color.FromArgb(185, 16, 22, 48);
    public static Color WaveformSelectionBadgeText { get; private set; } = Color.FromArgb(230, 240, 255);
    public static Color PhonemeGuideColor { get; private set; } = Color.FromArgb(72, 135, 195, 255);
    public static Color PhonemeGuideSelectedColor { get; private set; } = Color.FromArgb(170, 255, 215, 110);
    public static Color PhonemeBarColor { get; private set; } = Color.FromArgb(185, 42, 74, 118);
    public static Color PhonemeBarBreathColor { get; private set; } = Color.FromArgb(185, 66, 64, 104);
    public static Color PhonemeBarSelectedColor { get; private set; } = Color.FromArgb(210, 180, 108, 42);
    public static Color PhonemeBarDraggingColor { get; private set; } = Color.FromArgb(215, 200, 120, 48);
    public static Color PhonemeBarBorderColor { get; private set; } = Color.FromArgb(98, 146, 204);
    public static Color PhonemeBarFavoriteBorderColor { get; private set; } = Color.FromArgb(240, 196, 92);
    public static Color PhonemeBarSelectedBorderColor { get; private set; } = Color.FromArgb(255, 224, 130);
    public static Color PhonemeCueColor { get; private set; } = Color.FromArgb(210, 255, 210, 100);

    /// <summary>再生カーソル色。波形画面とピッチプレビューで共通に使う。</summary>
    public static Color PlaybackCursorColor { get; private set; } = Color.FromArgb(230, 255, 95, 95);

    /// <summary>再生済み区間の重ね塗り色。再生カーソルと同じ色相で薄く塗る。</summary>
    public static Color PlayedOverlayColor { get; private set; } = Color.FromArgb(28, 255, 95, 95);

    public static Color PitchCurveColor { get; private set; } = Color.FromArgb(100, 235, 150);
    public static Color PitchGridLineColor { get; private set; } = Color.FromArgb(55, 120, 140, 165);
    public static Color PitchAxisLabelColor { get; private set; } = Color.FromArgb(185, 210, 220, 230);
    public static Color PitchTimeLabelColor { get; private set; } = Color.FromArgb(200, 216, 232);
    public static Color PitchEmptyTextColor { get; private set; } = Color.Silver;

    public static Color ThumbnailWaveformColor { get; private set; } = Color.FromArgb(110, 165, 225);
    public static Color ThumbnailCenterLineColor { get; private set; } = Color.FromArgb(70, 130, 140, 160);
    public static Color ThumbnailCellFillColor { get; private set; } = Color.FromArgb(120, 70, 120, 225);
    public static Color ThumbnailCellOutlineColor { get; private set; } = Color.FromArgb(225, 70, 120, 225);
    public static Color ThumbnailCellCenterLineColor { get; private set; } = Color.FromArgb(150, 190, 200, 220);

    public static Color ErrorTextColor { get; private set; } = Color.OrangeRed;
    public static Color LinkColor { get; private set; } = Color.FromArgb(120, 180, 255);
    public static Color LinkActiveColor { get; private set; } = Color.FromArgb(170, 210, 255);
    public static Color LinkVisitedColor { get; private set; } = Color.FromArgb(150, 185, 240);

    public static Color PhoneticVoicedColor { get; private set; } = Color.FromArgb(118, 226, 178);
    public static Color PhoneticDevoicedColor { get; private set; } = Color.FromArgb(245, 194, 96);
    public static Color PhoneticNasalColor { get; private set; } = Color.FromArgb(132, 206, 250);

    public static Color ChartBandColor { get; private set; } = Color.FromArgb(26, 79, 134, 247);
    public static Color ChartBarColor { get; private set; } = Color.FromArgb(190, 62, 132, 212);
    public static Color ChartBarBorderColor { get; private set; } = Color.FromArgb(140, 125, 185, 255);
    public static Color ChartPrimaryColor { get; private set; } = Color.FromArgb(56, 211, 153);
    public static Color ChartComparisonColor { get; private set; } = Color.FromArgb(244, 180, 74);
    public static Color ChartMedianColor { get; private set; } = Color.FromArgb(220, 230, 245);
    public static Color ChartLegendBackground { get; private set; } = Color.FromArgb(210, 16, 18, 34);

    public static AppThemeMode ParseMode(string? mode) =>
        string.Equals(mode, LightOrangeThemeId, StringComparison.OrdinalIgnoreCase)
            ? AppThemeMode.LightOrange
            : AppThemeMode.Dark;

    public static string ToSettingValue(AppThemeMode mode) =>
        mode == AppThemeMode.LightOrange ? LightOrangeThemeId : DarkThemeId;

    public static void ApplyTheme(AppThemeMode mode)
    {
        CurrentMode = mode;
        if (mode == AppThemeMode.LightOrange)
            ApplyLightOrangePalette();
        else
            ApplyDarkPalette();
    }

    private static void ApplyDarkPalette()
    {
        AppBackground = Color.FromArgb(18, 20, 34);
        NavBackground = Color.FromArgb(14, 15, 28);
        SurfacePanel = Color.FromArgb(32, 34, 48);
        SurfaceElevated = Color.FromArgb(44, 46, 62);
        InputBackground = Color.FromArgb(24, 26, 40);

        WaveformViewportBackground = Color.FromArgb(12, 14, 30);
        WaveformCoreBackground = Color.FromArgb(14, 16, 34);
        WaveformOverlapBackground = Color.FromArgb(28, 31, 50);
        WaveformOutOfRangeBackground = Color.FromArgb(8, 9, 20);
        WaveformBorder = Color.FromArgb(38, 41, 64);

        ButtonBackground = Color.FromArgb(52, 55, 74);
        ButtonHover = Color.FromArgb(68, 72, 96);
        ButtonBorder = Color.FromArgb(78, 82, 108);
        PrimaryButtonBackground = Color.FromArgb(52, 94, 152);
        PrimaryButtonHover = Color.FromArgb(66, 112, 176);
        PrimaryButtonBorder = Color.FromArgb(84, 130, 194);

        NavActiveButton = Color.FromArgb(64, 72, 104);
        NavInactiveButton = Color.FromArgb(38, 40, 58);
        NavAccentColor = PrimaryButtonBorder;
        FocusBorderColor = Color.FromArgb(150, 200, 255);

        GridBackground = Color.FromArgb(16, 18, 34);
        GridAlternateRow = Color.FromArgb(22, 24, 42);
        GridHeaderBackground = Color.FromArgb(40, 42, 58);
        GridLine = Color.FromArgb(54, 57, 78);
        SelectionBackground = Color.FromArgb(58, 78, 120);
        InactiveSelectionBackground = Color.FromArgb(46, 48, 66);

        TextPrimary = Color.FromArgb(236, 238, 246);
        TextMuted = Color.FromArgb(172, 176, 194);

        WaveformLineColor = Color.FromArgb(46, 152, 224);
        WaveformLineFaintColor = Color.FromArgb(115, 46, 152, 224);
        WaveformCenterLineColor = Color.FromArgb(65, 255, 255, 255);
        WaveformBoundaryColor = Color.FromArgb(48, 52, 76);
        WaveformRowSeparatorColor = Color.FromArgb(24, 26, 46);
        WaveformSelectionFillColor = Color.FromArgb(78, 95, 175, 255);
        WaveformSelectionEdgeColor = Color.FromArgb(240, 248, 255);
        WaveformSelectionBadgeBackground = Color.FromArgb(185, 16, 22, 48);
        WaveformSelectionBadgeText = Color.FromArgb(230, 240, 255);
        PhonemeGuideColor = Color.FromArgb(72, 135, 195, 255);
        PhonemeGuideSelectedColor = Color.FromArgb(170, 255, 215, 110);
        PhonemeBarColor = Color.FromArgb(185, 42, 74, 118);
        PhonemeBarBreathColor = Color.FromArgb(185, 66, 64, 104);
        PhonemeBarSelectedColor = Color.FromArgb(210, 180, 108, 42);
        PhonemeBarDraggingColor = Color.FromArgb(215, 200, 120, 48);
        PhonemeBarBorderColor = Color.FromArgb(98, 146, 204);
        PhonemeBarFavoriteBorderColor = Color.FromArgb(240, 196, 92);
        PhonemeBarSelectedBorderColor = Color.FromArgb(255, 224, 130);
        PhonemeCueColor = Color.FromArgb(210, 255, 210, 100);

        PlaybackCursorColor = Color.FromArgb(230, 255, 95, 95);
        PlayedOverlayColor = Color.FromArgb(28, 255, 95, 95);

        PitchCurveColor = Color.FromArgb(100, 235, 150);
        PitchGridLineColor = Color.FromArgb(55, 120, 140, 165);
        PitchAxisLabelColor = Color.FromArgb(185, 210, 220, 230);
        PitchTimeLabelColor = Color.FromArgb(200, 216, 232);
        PitchEmptyTextColor = Color.Silver;

        ThumbnailWaveformColor = Color.FromArgb(110, 165, 225);
        ThumbnailCenterLineColor = Color.FromArgb(70, 130, 140, 160);
        ThumbnailCellFillColor = Color.FromArgb(120, 70, 120, 225);
        ThumbnailCellOutlineColor = Color.FromArgb(225, 70, 120, 225);
        ThumbnailCellCenterLineColor = Color.FromArgb(150, 190, 200, 220);

        ErrorTextColor = Color.OrangeRed;
        LinkColor = Color.FromArgb(120, 180, 255);
        LinkActiveColor = Color.FromArgb(170, 210, 255);
        LinkVisitedColor = Color.FromArgb(150, 185, 240);

        PhoneticVoicedColor = Color.FromArgb(118, 226, 178);
        PhoneticDevoicedColor = Color.FromArgb(245, 194, 96);
        PhoneticNasalColor = Color.FromArgb(132, 206, 250);

        ChartBandColor = Color.FromArgb(26, 79, 134, 247);
        ChartBarColor = Color.FromArgb(190, 62, 132, 212);
        ChartBarBorderColor = Color.FromArgb(140, 125, 185, 255);
        ChartPrimaryColor = Color.FromArgb(56, 211, 153);
        ChartComparisonColor = Color.FromArgb(244, 180, 74);
        ChartMedianColor = Color.FromArgb(220, 230, 245);
        ChartLegendBackground = Color.FromArgb(210, 16, 18, 34);
    }

    private static void ApplyLightOrangePalette()
    {
        AppBackground = Color.FromArgb(250, 249, 247);
        NavBackground = Color.FromArgb(244, 241, 236);
        SurfacePanel = Color.FromArgb(255, 255, 255);
        SurfaceElevated = Color.FromArgb(248, 245, 240);
        InputBackground = Color.FromArgb(255, 255, 255);

        WaveformViewportBackground = Color.FromArgb(255, 255, 255);
        WaveformCoreBackground = Color.FromArgb(255, 255, 255);
        WaveformOverlapBackground = Color.FromArgb(246, 242, 236);
        WaveformOutOfRangeBackground = Color.FromArgb(234, 230, 223);
        WaveformBorder = Color.FromArgb(208, 200, 188);

        ButtonBackground = Color.FromArgb(255, 255, 255);
        ButtonHover = Color.FromArgb(255, 240, 216);
        ButtonBorder = Color.FromArgb(58, 52, 46);
        PrimaryButtonBackground = Color.FromArgb(255, 140, 0);
        PrimaryButtonHover = Color.FromArgb(255, 162, 48);
        PrimaryButtonBorder = Color.FromArgb(28, 25, 22);

        NavActiveButton = Color.FromArgb(255, 230, 194);
        NavInactiveButton = Color.FromArgb(255, 255, 255);
        NavAccentColor = Color.FromArgb(255, 140, 0);
        FocusBorderColor = Color.FromArgb(255, 128, 0);

        GridBackground = Color.FromArgb(255, 255, 255);
        GridAlternateRow = Color.FromArgb(250, 247, 242);
        GridHeaderBackground = Color.FromArgb(242, 238, 232);
        GridLine = Color.FromArgb(222, 216, 206);
        SelectionBackground = Color.FromArgb(255, 222, 173);
        InactiveSelectionBackground = Color.FromArgb(236, 231, 223);

        TextPrimary = Color.FromArgb(26, 23, 20);
        TextMuted = Color.FromArgb(106, 98, 90);

        WaveformLineColor = Color.FromArgb(255, 140, 0);
        WaveformLineFaintColor = Color.FromArgb(92, 255, 140, 0);
        WaveformCenterLineColor = Color.FromArgb(190, 26, 23, 20);
        WaveformBoundaryColor = Color.FromArgb(255, 168, 64);
        WaveformRowSeparatorColor = Color.FromArgb(230, 224, 214);
        WaveformSelectionFillColor = Color.FromArgb(72, 255, 140, 0);
        WaveformSelectionEdgeColor = Color.FromArgb(214, 98, 0);
        WaveformSelectionBadgeBackground = Color.FromArgb(235, 26, 23, 20);
        WaveformSelectionBadgeText = Color.FromArgb(255, 255, 255);
        PhonemeGuideColor = Color.FromArgb(120, 255, 140, 0);
        PhonemeGuideSelectedColor = Color.FromArgb(210, 26, 23, 20);
        PhonemeBarColor = Color.FromArgb(235, 255, 244, 228);
        PhonemeBarBreathColor = Color.FromArgb(230, 235, 231, 224);
        PhonemeBarSelectedColor = Color.FromArgb(240, 255, 140, 0);
        PhonemeBarDraggingColor = Color.FromArgb(245, 255, 164, 52);
        PhonemeBarBorderColor = Color.FromArgb(218, 122, 0);
        PhonemeBarFavoriteBorderColor = Color.FromArgb(196, 86, 0);
        PhonemeBarSelectedBorderColor = Color.FromArgb(26, 23, 20);
        PhonemeCueColor = Color.FromArgb(220, 26, 23, 20);

        PlaybackCursorColor = Color.FromArgb(230, 26, 23, 20);
        PlayedOverlayColor = Color.FromArgb(40, 255, 140, 0);

        PitchCurveColor = Color.FromArgb(230, 112, 0);
        PitchGridLineColor = Color.FromArgb(70, 150, 140, 126);
        PitchAxisLabelColor = Color.FromArgb(100, 92, 84);
        PitchTimeLabelColor = Color.FromArgb(62, 56, 50);
        PitchEmptyTextColor = Color.FromArgb(120, 112, 104);

        ThumbnailWaveformColor = Color.FromArgb(240, 128, 0);
        ThumbnailCenterLineColor = Color.FromArgb(120, 48, 42, 36);
        ThumbnailCellFillColor = Color.FromArgb(95, 255, 140, 0);
        ThumbnailCellOutlineColor = Color.FromArgb(225, 230, 118, 0);
        ThumbnailCellCenterLineColor = Color.FromArgb(160, 48, 42, 36);

        ErrorTextColor = Color.FromArgb(196, 48, 24);
        LinkColor = Color.FromArgb(204, 92, 0);
        LinkActiveColor = Color.FromArgb(255, 128, 0);
        LinkVisitedColor = Color.FromArgb(138, 74, 24);

        PhoneticVoicedColor = Color.FromArgb(14, 128, 86);
        PhoneticDevoicedColor = Color.FromArgb(184, 98, 0);
        PhoneticNasalColor = Color.FromArgb(24, 102, 178);

        ChartBandColor = Color.FromArgb(34, 255, 140, 0);
        ChartBarColor = Color.FromArgb(185, 255, 148, 28);
        ChartBarBorderColor = Color.FromArgb(200, 198, 96, 0);
        ChartPrimaryColor = Color.FromArgb(214, 96, 0);
        ChartComparisonColor = Color.FromArgb(46, 122, 178);
        ChartMedianColor = Color.FromArgb(26, 23, 20);
        ChartLegendBackground = Color.FromArgb(235, 255, 255, 255);
    }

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
