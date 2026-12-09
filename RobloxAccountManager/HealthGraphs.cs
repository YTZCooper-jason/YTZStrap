// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Drawing.Drawing2D;
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v2.5: shared look of the Diagnostics graphs: plain GDI+ on StrapControlBase (no chart
/// library), theme colors from StrapPalette, axis captions drawn inside the plot so nothing
/// can be clipped by the layout.
/// </summary>
public abstract class StrapGraphBase : StrapControlBase
{
    protected StrapGraphBase()
    {
        Font = StrapFonts.Small;
        AccessibleRole = AccessibleRole.Chart; // v2.6
    }

    protected static readonly TextFormatFlags CaptionFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    /// <summary>The plot rectangle (room for the bottom captions and the left scale).</summary>
    protected Rectangle Plot
    {
        get
        {
            int left = S(30);
            int bottom = Font.Height + S(6);
            return new Rectangle(left, S(6), Math.Max(S(20), Width - left - S(6)), Math.Max(S(20), Height - S(6) - bottom));
        }
    }

    protected void DrawCaption(Graphics g, string text, int x, int y, TextFormatFlags align, Color? color = null) =>
        TextRenderer.DrawText(g, text, Font, new Rectangle(x, y, Width, Font.Height + S(2)), color ?? StrapPalette.Muted, Color.Transparent, CaptionFlags | align);

    protected void DrawBottomCaptions(Graphics g, Rectangle plot, string left, string right)
    {
        int y = plot.Bottom + S(4);
        TextRenderer.DrawText(g, left, Font, new Point(plot.Left, y), StrapPalette.Muted, CaptionFlags);
        Size size = TextRenderer.MeasureText(g, right, Font, Size.Empty, CaptionFlags);
        TextRenderer.DrawText(g, right, Font, new Point(plot.Right - size.Width, y), StrapPalette.Muted, CaptionFlags);
    }

    protected void DrawEmpty(Graphics g, Rectangle plot, string text)
    {
        TextRenderer.DrawText(g, text, StrapFonts.Body, plot, StrapPalette.Muted, Color.Transparent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    protected static Color Blend(Color back, Color fore, double amount) => Color.FromArgb(
        (int)(back.R + (fore.R - back.R) * amount),
        (int)(back.G + (fore.G - back.G) * amount),
        (int)(back.B + (fore.B - back.B) * amount));
}

/// <summary>
/// v2.5: "Health Score Over Time": the last hour of ClientHealthMonitor.History as a line with a
/// soft fill, 0-100 scale with the band lines (50 / 75 / 90) in their band colors.
/// </summary>
public sealed class HealthScoreGraph : StrapGraphBase
{
    private IReadOnlyList<(DateTime AtUtc, int Score)> _points = Array.Empty<(DateTime, int)>();
    private DateTime _nowUtc = DateTime.UtcNow;

    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public TimeSpan Window { get; set; } = DiagnosticsAnalyzer.TrendWindow;

    /// <summary>v2.6: the left bottom caption (null: "60 min ago") and the text with no points (History page).</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? StartCaption { get; set; }

    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string EmptyText { get; set; } = "Collecting samples…";

    public void SetHistory(IReadOnlyList<(DateTime AtUtc, int Score)> points, DateTime nowUtc)
    {
        _points = points;
        _nowUtc = nowUtc;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color back = ParentBack;
        g.Clear(back);
        StrapUi.HighQuality(g);

        Rectangle plot = Plot;
        float Y(int score) => plot.Bottom - plot.Height * Math.Clamp(score, 0, 100) / 100f;

        // Scale: 0 and 100, and the band thresholds.
        foreach ((int value, Color bandColor) in new[] { (100, StrapPalette.Border), (90, HealthScore.ColorOf(HealthBand.Excellent)),
                     (75, HealthScore.ColorOf(HealthBand.Good)), (50, HealthScore.ColorOf(HealthBand.NeedsAttention)), (0, StrapPalette.Border) })
        {
            float y = Y(value);
            using var pen = new Pen(value is 0 or 100 ? StrapPalette.Border : Blend(back, bandColor, 0.45), 1f);
            if (value is not 0 and not 100) pen.DashStyle = DashStyle.Dash;
            g.DrawLine(pen, plot.Left, y, plot.Right, y);
            if (value == 90) continue; // Too close to 100 for its own caption; the line says it.
            string caption = value.ToString(CultureInfo.InvariantCulture);
            Size size = TextRenderer.MeasureText(g, caption, Font, Size.Empty, CaptionFlags);
            TextRenderer.DrawText(g, caption, Font, new Point(plot.Left - S(6) - size.Width, (int)(y - size.Height / 2f)), StrapPalette.Muted, CaptionFlags);
        }

        DrawBottomCaptions(g, plot, StartCaption ?? (int)Window.TotalMinutes + " min ago", "now");

        DateTime start = _nowUtc - Window;
        List<(DateTime AtUtc, int Score)> points = _points.Where(p => p.AtUtc >= start && p.AtUtc <= _nowUtc.AddSeconds(5)).ToList();
        if (points.Count == 0)
        {
            DrawEmpty(g, plot, EmptyText);
            return;
        }

        float X(DateTime at) => plot.Left + plot.Width * (float)Math.Clamp((at - start).TotalSeconds / Window.TotalSeconds, 0, 1);
        PointF[] line = points.Select(p => new PointF(X(p.AtUtc), Y(p.Score))).ToArray();
        Color color = HealthScore.ColorOf(HealthScore.BandOf(points[^1].Score));

        if (line.Length == 1)
        {
            float r = S(3);
            using var dot = new SolidBrush(color);
            g.FillEllipse(dot, line[0].X - r, line[0].Y - r, 2 * r, 2 * r);
            return;
        }

        using (var fillPath = new GraphicsPath())
        {
            fillPath.AddLines(line);
            fillPath.AddLine(line[^1].X, line[^1].Y, line[^1].X, plot.Bottom);
            fillPath.AddLine(line[^1].X, plot.Bottom, line[0].X, plot.Bottom);
            fillPath.CloseFigure();
            using var fill = new LinearGradientBrush(new RectangleF(plot.Left, plot.Top, plot.Width, plot.Height + 1),
                Color.FromArgb(90, color), Color.FromArgb(0, color), LinearGradientMode.Vertical);
            g.FillPath(fill, fillPath);
        }

        using (var pen = new Pen(color, Math.Max(1.5f, S(2))) { LineJoin = LineJoin.Round })
        {
            g.DrawLines(pen, line);
        }

        float radius = S(3);
        using var last = new SolidBrush(color);
        g.FillEllipse(last, line[^1].X - radius, line[^1].Y - radius, 2 * radius, 2 * radius);
    }
}

/// <summary>
/// v2.5: "Repair Activity Over Time": repairs per hour for the last 24 hours (from
/// RepairHistoryManager), stacked bars: successful (emerald) under failed (coral).
/// </summary>
public sealed class RepairActivityGraph : StrapGraphBase
{
    private IReadOnlyList<RepairActivityBucket> _buckets = Array.Empty<RepairActivityBucket>();

    /// <summary>v2.6: "h" (hourly buckets, Diagnostics) or "d" (daily buckets, History).</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string BucketUnit { get; set; } = "h";

    public void SetActivity(IReadOnlyList<RepairActivityBucket> buckets)
    {
        _buckets = buckets;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color back = ParentBack;
        g.Clear(back);
        StrapUi.HighQuality(g);

        Rectangle plot = Plot;
        int max = Math.Max(1, _buckets.Count == 0 ? 1 : _buckets.Max(b => b.Total));
        int top = max <= 4 ? max : (int)Math.Ceiling(max / 2.0) * 2;

        using (var pen = new Pen(StrapPalette.Border, 1f))
        {
            g.DrawLine(pen, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
            g.DrawLine(pen, plot.Left, plot.Top, plot.Right, plot.Top);
        }

        foreach (int value in new[] { 0, top })
        {
            float y = value == 0 ? plot.Bottom : plot.Top;
            string caption = value.ToString(CultureInfo.InvariantCulture);
            Size size = TextRenderer.MeasureText(g, caption, Font, Size.Empty, CaptionFlags);
            TextRenderer.DrawText(g, caption, Font, new Point(plot.Left - S(6) - size.Width, (int)(y - size.Height / 2f)), StrapPalette.Muted, CaptionFlags);
        }

        DrawBottomCaptions(g, plot, _buckets.Count + " " + BucketUnit + " ago", "now");

        if (_buckets.Count == 0 || _buckets.All(b => b.Total == 0))
        {
            DrawEmpty(g, plot, "No repairs in the last " + Math.Max(1, _buckets.Count) + (BucketUnit == "d" ? " days" : " hours"));
            return;
        }

        float slot = plot.Width / (float)_buckets.Count;
        float barWidth = Math.Max(2f, slot * 0.62f);
        float unit = plot.Height / (float)top;

        using var okBrush = new SolidBrush(StrapPalette.Emerald);
        using var badBrush = new SolidBrush(StrapPalette.Coral);
        for (int i = 0; i < _buckets.Count; i++)
        {
            RepairActivityBucket b = _buckets[i];
            if (b.Total == 0) continue;

            float x = plot.Left + i * slot + (slot - barWidth) / 2f;
            float okHeight = b.Succeeded * unit;
            float badHeight = b.Failed * unit;
            if (okHeight > 0) g.FillRectangle(okBrush, x, plot.Bottom - okHeight, barWidth, okHeight);
            if (badHeight > 0) g.FillRectangle(badBrush, x, plot.Bottom - okHeight - badHeight, barWidth, badHeight);
        }
    }
}
