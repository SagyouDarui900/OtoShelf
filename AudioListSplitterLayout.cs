namespace OtoShelf;

/// <summary>
/// Audio List の3ペインスプリッタの比率計算・復元・最小サイズ制御の純粋関数群。
/// AudioListView から分離した。状態を持たず、入力値だけから結果を返す。
/// </summary>
internal static class AudioListSplitterLayout
{
    internal const int AudioListSplitterWidth = 4;
    internal const int FolderPaneMinSize = 160;
    internal const int ListPaneMinSize = 320;
    internal const int PreviewPaneMinSize = 240;

    // 従来の TableLayoutPanel の比率（23/42/35）から導いた初期比率。
    // フォルダーは全体の 23%、一覧は内側（42+35）のうち 42/77。
    internal const double DefaultFolderRatio = 23.0 / 100.0;
    internal const double DefaultListRatio = 42.0 / 77.0;

    /// <summary>
    /// SplitterDistance の候補を有効範囲へ寄せる。
    /// 有効範囲は [panel1MinSize, totalSize - splitterWidth - panel2MinSize]。
    /// 全体が小さく上限が下限を下回る場合は panel1MinSize を優先し、
    /// Panel2 側が最小値を下回ることを許容する（呼び出し側は十分な幅がある場合だけ適用する）。
    /// </summary>
    internal static int ClampSplitterDistance(
        int desiredDistance,
        int totalSize,
        int splitterWidth,
        int panel1MinSize,
        int panel2MinSize)
    {
        var effectiveSplitterWidth = Math.Max(0, splitterWidth);
        var effectivePanel1MinSize = Math.Max(0, panel1MinSize);
        var effectivePanel2MinSize = Math.Max(0, panel2MinSize);
        var maxDistance = totalSize - effectiveSplitterWidth - effectivePanel2MinSize;
        if (maxDistance < effectivePanel1MinSize)
            return effectivePanel1MinSize;
        return Math.Clamp(desiredDistance, effectivePanel1MinSize, maxDistance);
    }

    /// <summary>
    /// 位置から希望比率を求める。比率はスプリッター幅を除いた利用可能幅に対する
    /// Panel1 幅の割合で、[0, 1] へ寄せる。利用可能幅が無い場合は 0 を返す。
    /// </summary>
    internal static double RatioFromDistance(int distance, int totalSize, int splitterWidth)
    {
        var available = totalSize - Math.Max(0, splitterWidth);
        if (available <= 0)
            return 0.0;
        return Math.Clamp(distance / (double)available, 0.0, 1.0);
    }

    /// <summary>
    /// 希望比率から希望位置（クランプ前）を求める。
    /// 利用可能幅へ比率を掛け、四捨五入（AwayFromZero）する。
    /// 保存するのはこの希望位置であり、クランプ後の表示位置ではない。
    /// </summary>
    internal static int DesiredDistanceFromRatio(double desiredRatio, int totalSize, int splitterWidth) =>
        (int)Math.Round(
            Math.Max(0, totalSize - Math.Max(0, splitterWidth)) * Math.Clamp(desiredRatio, 0.0, 1.0),
            MidpointRounding.AwayFromZero);

    /// <summary>希望比率から表示位置（クランプ後）を求める。</summary>
    internal static int DisplayDistanceFromRatio(
        double desiredRatio,
        int totalSize,
        int splitterWidth,
        int panel1MinSize,
        int panel2MinSize) =>
        ClampSplitterDistance(
            DesiredDistanceFromRatio(desiredRatio, totalSize, splitterWidth),
            totalSize,
            splitterWidth,
            panel1MinSize,
            panel2MinSize);

    /// <summary>
    /// 初期化時の希望比率。保存値があれば現在の全体幅に対する比率へ換算し、
    /// 無ければ既定比率を使う。保存値は希望位置（絶対値）として保存されているため、
    /// ウィンドウサイズが保存時と同じ場合は元の比率がそのまま復元される。
    /// </summary>
    internal static double InitialDesiredRatio(
        int? savedDistance,
        int totalSize,
        int splitterWidth,
        double defaultRatio) =>
        savedDistance is { } saved
            ? RatioFromDistance(saved, totalSize, splitterWidth)
            : Math.Clamp(defaultRatio, 0.0, 1.0);

    /// <summary>
    /// 保存値または既定比率から初期表示位置を返す。
    /// 希望比率を経由するため、保存値が有効範囲の外にある場合も
    /// クランプ結果は保存値を直接クランプした場合と概ね一致する。
    /// ただし保存値→比率→希望位置の往復で四捨五入が入るため、
    /// 境界付近では 1px ずれる場合がある。
    /// </summary>
    internal static int ResolveSplitterDistance(
        int? savedDistance,
        int totalSize,
        int splitterWidth,
        int panel1MinSize,
        int panel2MinSize,
        double defaultPanel1Ratio) =>
        DisplayDistanceFromRatio(
            InitialDesiredRatio(savedDistance, totalSize, splitterWidth, defaultPanel1Ratio),
            totalSize,
            splitterWidth,
            panel1MinSize,
            panel2MinSize);

    /// <summary>
    /// 外側 SplitContainer の Panel2（内側全体）の最小幅。
    /// プレビュー折りたたみ時は一覧分だけ、展開時は一覧+スプリッター+プレビュー分。
    /// </summary>
    internal static int OuterPanel2MinSize(bool previewCollapsed) =>
        previewCollapsed
            ? ListPaneMinSize
            : ListPaneMinSize + AudioListSplitterWidth + PreviewPaneMinSize;

    /// <summary>
    /// 最小幅へ掛ける倍率の上限。最小ウィンドウ（1000px、ナビ179px、枠16px）で
    /// 3ペインとスプリッターの合計が805px以下に収まる値である
    /// （(805-8)/720 ≒ 1.1069 のため 1.10 とする）。
    /// </summary>
    internal const double MaxPaneMinSizeScaleFactor = 1.10;

    /// <summary>
    /// 3ペインの最小幅をUIフォントサイズへ連動させる。基準値はフォント9pt時の
    /// 従来値であり、倍率は <see cref="MaxPaneMinSizeScaleFactor"/> を上限とする。
    /// フォント14ptでは 176 / 352 / 264（合計800px）になる。
    /// </summary>
    internal static (int Folder, int List, int Preview) ScaledPaneMinSizes(double fontSize)
    {
        var clampedFontSize = double.IsFinite(fontSize)
            ? Math.Clamp(fontSize, OtoShelf.Models.AppSettings.MinUiFontSize, OtoShelf.Models.AppSettings.MaxUiFontSize)
            : OtoShelf.Models.AppSettings.DefaultUiFontSize;
        var factor = Math.Min(
            clampedFontSize / OtoShelf.Models.AppSettings.DefaultUiFontSize,
            MaxPaneMinSizeScaleFactor);
        return (
            ScalePaneMinSize(FolderPaneMinSize, factor),
            ScalePaneMinSize(ListPaneMinSize, factor),
            ScalePaneMinSize(PreviewPaneMinSize, factor));
    }

    private static int ScalePaneMinSize(int baseSize, double factor) =>
        (int)Math.Round(baseSize * factor, MidpointRounding.AwayFromZero);

    /// <summary>フォントサイズ連動版の外側 Panel2 最小幅。</summary>
    internal static int OuterPanel2MinSize(bool previewCollapsed, double fontSize)
    {
        var (_, list, preview) = ScaledPaneMinSizes(fontSize);
        return previewCollapsed
            ? list
            : list + AudioListSplitterWidth + preview;
    }
}
