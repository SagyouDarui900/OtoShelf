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

    /// <summary>アクティブナビボタンの左端アクセントバー色。</summary>
    public static readonly Color NavAccentColor = PrimaryButtonBorder;

    /// <summary>フォーカス時の枠色。通常の枠色より明るくし、対比を強める。</summary>
    public static readonly Color FocusBorderColor = Color.FromArgb(150, 200, 255);

    public static readonly Color GridBackground = Color.FromArgb(16, 18, 34);
    public static readonly Color GridAlternateRow = Color.FromArgb(22, 24, 42);
    public static readonly Color GridHeaderBackground = Color.FromArgb(40, 42, 58);
    public static readonly Color GridLine = Color.FromArgb(54, 57, 78);
    public static readonly Color SelectionBackground = Color.FromArgb(58, 78, 120);

    /// <summary>フォーカスを失ったコントロールの選択背景色。操作対象でないことを色で示す。</summary>
    public static readonly Color InactiveSelectionBackground = Color.FromArgb(46, 48, 66);

    /// <summary>選択背景色をフォーカス有無で使い分ける。</summary>
    internal static Color GetSelectionBackground(bool hasFocus) =>
        hasFocus ? SelectionBackground : InactiveSelectionBackground;

    public static readonly Color TextPrimary = Color.FromArgb(236, 238, 246);
    public static readonly Color TextMuted = Color.FromArgb(172, 176, 194);

    // 波形・ピッチ描画の色。WaveformPanel と AudioPitchPreviewPanel で役割が重なる色は
    // ここへ集約し、両画面で同じ値を使う。
    public static readonly Color WaveformLineColor = Color.FromArgb(46, 152, 224);
    public static readonly Color WaveformLineFaintColor = Color.FromArgb(115, 46, 152, 224);
    public static readonly Color WaveformCenterLineColor = Color.FromArgb(65, 255, 255, 255);
    public static readonly Color WaveformBoundaryColor = Color.FromArgb(48, 52, 76);
    public static readonly Color WaveformRowSeparatorColor = Color.FromArgb(24, 26, 46);
    public static readonly Color WaveformSelectionFillColor = Color.FromArgb(78, 95, 175, 255);
    public static readonly Color WaveformSelectionEdgeColor = Color.FromArgb(240, 248, 255);
    public static readonly Color WaveformSelectionBadgeBackground = Color.FromArgb(185, 16, 22, 48);
    public static readonly Color WaveformSelectionBadgeText = Color.FromArgb(230, 240, 255);
    public static readonly Color PhonemeGuideColor = Color.FromArgb(72, 135, 195, 255);
    public static readonly Color PhonemeGuideSelectedColor = Color.FromArgb(170, 255, 215, 110);
    public static readonly Color PhonemeBarColor = Color.FromArgb(185, 42, 74, 118);
    public static readonly Color PhonemeBarBreathColor = Color.FromArgb(185, 66, 64, 104);
    public static readonly Color PhonemeBarSelectedColor = Color.FromArgb(210, 180, 108, 42);
    public static readonly Color PhonemeBarDraggingColor = Color.FromArgb(215, 200, 120, 48);
    public static readonly Color PhonemeBarBorderColor = Color.FromArgb(98, 146, 204);
    public static readonly Color PhonemeBarFavoriteBorderColor = Color.FromArgb(240, 196, 92);
    public static readonly Color PhonemeBarSelectedBorderColor = Color.FromArgb(255, 224, 130);
    public static readonly Color PhonemeCueColor = Color.FromArgb(210, 255, 210, 100);

    /// <summary>再生カーソル色。波形画面とピッチプレビューで共通に使う。</summary>
    public static readonly Color PlaybackCursorColor = Color.FromArgb(230, 255, 95, 95);

    /// <summary>再生済み区間の重ね塗り色。再生カーソルと同じ色相で薄く塗る。</summary>
    public static readonly Color PlayedOverlayColor = Color.FromArgb(28, 255, 95, 95);

    public static readonly Color PitchCurveColor = Color.FromArgb(100, 235, 150);
    public static readonly Color PitchGridLineColor = Color.FromArgb(55, 120, 140, 165);
    public static readonly Color PitchAxisLabelColor = Color.FromArgb(185, 210, 220, 230);
    public static readonly Color PitchTimeLabelColor = Color.FromArgb(200, 216, 232);
    public static readonly Color PitchEmptyTextColor = Color.Silver;

    public static readonly Color ThumbnailWaveformColor = Color.FromArgb(110, 165, 225);
    public static readonly Color ThumbnailCenterLineColor = Color.FromArgb(70, 130, 140, 160);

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
