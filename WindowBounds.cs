namespace OtoShelf;

/// <summary>
/// ウィンドウ位置の作業領域への収め方。MainForm から分離した純粋関数。
/// 画面の作業領域の取得は呼び出し側が行う。
/// </summary>
internal static class WindowBounds
{
    public static Rectangle ClampToWorkingArea(Rectangle bounds, Rectangle workingArea)
    {
        var width = Math.Min(bounds.Width, workingArea.Width);
        var height = Math.Min(bounds.Height, workingArea.Height);
        var left = Math.Clamp(bounds.Left, workingArea.Left, Math.Max(workingArea.Left, workingArea.Right - width));
        var top = Math.Clamp(bounds.Top, workingArea.Top, Math.Max(workingArea.Top, workingArea.Bottom - height));
        return new Rectangle(left, top, width, height);
    }
}
