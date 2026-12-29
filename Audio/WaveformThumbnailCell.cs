using OtoShelf.Models;

namespace OtoShelf.Audio;

public sealed class WaveformThumbnailColumn : DataGridViewColumn
{
    public WaveformThumbnailColumn()
        : this(_ => null)
    {
    }

    public WaveformThumbnailColumn(Func<PhonemeEntry, WaveFile?> waveProvider)
        : base(new WaveformThumbnailCell(waveProvider))
    {
        HeaderText = "波形";
        Name = "Waveform";
        Width = 260;
        MinimumWidth = 160;
        SortMode = DataGridViewColumnSortMode.NotSortable;
    }

    public override object Clone()
    {
        var clone = (WaveformThumbnailColumn)base.Clone();
        clone.CellTemplate = CellTemplate is WaveformThumbnailCell cell
            ? new WaveformThumbnailCell(cell.WaveProvider)
            : CellTemplate;
        return clone;
    }
}

public sealed class WaveformThumbnailCell : DataGridViewCell
{
    public WaveformThumbnailCell()
        : this(_ => null)
    {
    }

    public WaveformThumbnailCell(Func<PhonemeEntry, WaveFile?> waveProvider)
    {
        WaveProvider = waveProvider ?? throw new ArgumentNullException(nameof(waveProvider));
    }

    public Func<PhonemeEntry, WaveFile?> WaveProvider { get; private set; }

    public override Type EditType => null!;

    public override Type FormattedValueType => typeof(string);

    public override object Clone()
    {
        var clone = (WaveformThumbnailCell)base.Clone();
        clone.WaveProvider = WaveProvider;
        return clone;
    }

    protected override void Paint(
        Graphics graphics,
        Rectangle clipBounds,
        Rectangle cellBounds,
        int rowIndex,
        DataGridViewElementStates cellState,
        object? value,
        object? formattedValue,
        string? errorText,
        DataGridViewCellStyle cellStyle,
        DataGridViewAdvancedBorderStyle advancedBorderStyle,
        DataGridViewPaintParts paintParts)
    {
        if (rowIndex < 0 || DataGridView is null || rowIndex >= DataGridView.Rows.Count)
            return;

        var selected = (cellState & DataGridViewElementStates.Selected) != 0;
        var backColor = selected ? cellStyle.SelectionBackColor : cellStyle.BackColor;
        using (var backgroundBrush = new SolidBrush(backColor))
            graphics.FillRectangle(backgroundBrush, cellBounds);

        var gridColor = DataGridView?.GridColor ?? UiTheme.GridLine;
        using (var borderPen = new Pen(gridColor))
            graphics.DrawLine(borderPen, cellBounds.Left, cellBounds.Bottom - 1, cellBounds.Right - 1, cellBounds.Bottom - 1);

        if (DataGridView?.Rows[rowIndex].DataBoundItem is not PhonemeEntry entry)
            return;

        var wave = WaveProvider(entry);
        if (wave is null || wave.DetailedPreviewPeaks.Count == 0 || wave.DurationSeconds <= 0)
            return;

        var verticalInset = Math.Min(4, Math.Max(1, cellBounds.Height / 6));
        var area = Rectangle.Inflate(cellBounds, -5, -verticalInset);
        var peaks = wave.DetailedPreviewPeaks;
        var start = Math.Clamp((int)(entry.StartSeconds / wave.DurationSeconds * peaks.Count), 0, peaks.Count - 1);
        var end = Math.Clamp((int)(entry.EndSeconds / wave.DurationSeconds * peaks.Count), start + 1, peaks.Count);
        WaveformRenderer.Draw(
            graphics,
            area,
            peaks,
            start,
            end,
            UiTheme.ThumbnailCellFillColor,
            UiTheme.ThumbnailCellOutlineColor,
            UiTheme.ThumbnailCellCenterLineColor);
    }
}
