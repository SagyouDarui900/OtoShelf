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
