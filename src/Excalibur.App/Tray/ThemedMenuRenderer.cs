using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Excalibur.App.Tray;

/// <summary>
/// Paints the tray's right-click menu like the panel: theme background, bordered rounded cards
/// with micro section headers, tinted active selections, right-aligned wattage, and crisp icons.
/// </summary>
internal sealed class ThemedMenuRenderer(Theme theme) : ToolStripRenderer
{
    /// <summary>How far a group's card extends above its first and below its last item (px at 96 dpi).</summary>
    public const int CardPadding = 4;
    /// <summary>The cards' and the hover highlight's distance from the menu's sides (px at 96 dpi).</summary>
    private const int CardInset = 8, HoverInset = 12;
    /// <summary>Where every item's primary text starts: past the left pill/icon column.</summary>
    public const int TextInset = 32;

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        var g = e.Graphics;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        using (var back = new SolidBrush(theme.Back))
            g.FillRectangle(back, e.AffectedBounds);

        // Each group of items (between the gaps) sits on a bordered rounded card; the first group is the
        // status line and stays plain with a subtle accent divider underneath.
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float k = e.ToolStrip.DeviceDpi / 96f;
        using var card = new SolidBrush(theme.Card);
        using var border = new Pen(theme.Border, 1f);
        using var kickerFont = new Font("Segoe UI Semibold", 8f, FontStyle.Regular, GraphicsUnit.Point);

        var group = new List<ToolStripItem>();
        int index = 0;
        void Flush()
        {
            if (group.Count > 0)
            {
                if (index == 0)
                {
                    // Subtle fading accent line under the status header, matching MainWindow & TrayPanel.
                    int bottom = group.Max(i => i.Bounds.Bottom);
                    var line = new RectangleF(CardInset * k, bottom + 2 * k, e.ToolStrip.Width - 2 * CardInset * k, 1.5f * k);
                    if (line.Width > 1 && line.Height > 0)
                    {
                        using var grad = new LinearGradientBrush(line, theme.Accent, Color.FromArgb(0, theme.Accent), LinearGradientMode.Horizontal);
                        g.FillRectangle(grad, line);
                    }
                }
                else
                {
                    int pad = (int)Math.Round(CardPadding * k);
                    int top = group.Min(i => i.Bounds.Top) - pad;
                    int bottom = group.Max(i => i.Bounds.Bottom) + pad;
                    var rect = new RectangleF(CardInset * k, top, e.ToolStrip.Width - 2 * CardInset * k, bottom - top);
                    using var path = TrayIconRenderer.RoundedRect(rect, 8 * k);
                    g.FillPath(card, path);
                    g.DrawPath(border, path);

                    string? kicker = index switch
                    {
                        1 => "FAN PROFİLİ",
                        2 => "GÜÇ MODU",
                        _ => null,
                    };
                    if (kicker is not null)
                    {
                        TextRenderer.DrawText(g, kicker, kickerFont,
                            new Point((int)((CardInset + 4) * k), top - (int)(17 * k)),
                            theme.SubText, TextFormatFlags.NoPadding);
                    }
                }
                index++;
            }
            group.Clear();
        }
        foreach (ToolStripItem item in e.ToolStrip.Items)
        {
            if (item is ToolStripSeparator) Flush();
            else group.Add(item);
        }
        Flush();
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        // Windows 11 applies native rounded window borders via DwmSetWindowAttribute; skip square border there.
        if (Environment.OSVersion.Version.Build >= 22000) return;
        using var pen = new Pen(theme.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { } // no grey gutter

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (e.Item.Tag is "state")
        {
            using var back = new SolidBrush(theme.Back);
            e.Graphics.FillRectangle(back, new Rectangle(Point.Empty, e.Item.Size));
            return;
        }
        bool isChecked = e.Item is ToolStripMenuItem { Checked: true };
        bool hovered = e.Item.Selected && e.Item.Enabled;
        if (!isChecked && !hovered) return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float k = e.Item.Owner?.DeviceDpi / 96f ?? 1f;
        float width = e.Item.Owner?.Width ?? e.Item.Width;
        var r = new RectangleF(HoverInset * k - e.Item.Bounds.X, 2 * k, width - 2 * HoverInset * k, e.Item.Height - 4 * k);

        Color fillCol;
        if (isChecked)
        {
            double tint = theme.IsDark ? (hovered ? 0.26 : 0.18) : (hovered ? 0.18 : 0.12);
            fillCol = Blend(theme.Card, theme.Accent, tint);
        }
        else if (e.Item.Tag is "exit")
        {
            fillCol = Blend(theme.Card, Theme.Bad, theme.IsDark ? 0.22 : 0.14);
        }
        else
        {
            fillCol = theme.CardHover;
        }

        using var path = TrayIconRenderer.RoundedRect(r, 5 * k);
        using var fill = new SolidBrush(fillCol);
        g.FillPath(fill, path);
    }

    // The check is drawn with the text instead, so the pill can be centred on the text line.
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var g = e.Graphics;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        float k = e.Item.Owner?.DeviceDpi / 96f ?? 1f;
        float menuW = e.Item.Owner?.Width ?? e.Item.Width;
        bool heading = e.Item.Tag is "state";
        bool isChecked = e.Item is ToolStripMenuItem { Checked: true };

        if (heading)
        {
            string raw = e.Text ?? "";
            if (string.IsNullOrWhiteSpace(raw)) return;
            var measured = TextRenderer.MeasureText(g, raw, e.TextFont, Size.Empty, TextFormatFlags.NoPadding);
            int totalW = measured.Width;
            int dotGap = (int)(12 * k);
            int left = ((int)menuW - totalW + dotGap) / 2 - e.Item.Bounds.X;
            int top = (e.Item.Height - e.TextRectangle.Height) / 2 + (int)(2 * k);

            bool online = !raw.StartsWith("Fan kontrolüne", StringComparison.Ordinal);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float dotSize = 7 * k;
            using (var dot = new SolidBrush(online ? Theme.Ok : Theme.Off))
                g.FillEllipse(dot, left - dotGap, top + (e.TextRectangle.Height - dotSize) / 2f, dotSize, dotSize);

            e.TextColor = theme.Text;
            e.TextRectangle = new Rectangle(left, top, measured.Width + 4, e.TextRectangle.Height);
            base.OnRenderItemText(e);
            return;
        }

        bool isExit = e.Item.Tag is "exit";
        e.TextColor = isExit && e.Item.Selected ? Theme.Bad
            : e.Item.Enabled ? theme.Text
            : theme.SubText;

        var baseFont = e.TextFont ?? Control.DefaultFont;
        Font? boldFont = null;
        if (isChecked && !baseFont.Bold)
        {
            boldFont = new Font(baseFont, FontStyle.Bold);
            e.TextFont = boldFont;
        }

        try
        {
            var activeFont = e.TextFont ?? baseFont;
            string full = e.Text ?? "";
            int sepIdx = full.IndexOf(" · ", StringComparison.Ordinal);
            string primary = sepIdx >= 0 ? full[..sepIdx] : full;
            string? badge = sepIdx >= 0 ? full[(sepIdx + 3)..] : null;

            int left = (int)(TextInset * k) - e.Item.Bounds.X;
            var primarySize = TextRenderer.MeasureText(g, primary, activeFont, Size.Empty, TextFormatFlags.NoPadding);
            int textTop = (e.Item.Height - primarySize.Height) / 2;
            e.Text = primary;
            e.TextRectangle = new Rectangle(left, textTop, primarySize.Width + 4, primarySize.Height);
            base.OnRenderItemText(e);

            if (badge is not null)
            {
                using var badgeFont = new Font(activeFont.FontFamily, activeFont.Size * 0.92f, FontStyle.Regular, activeFont.Unit);
                var badgeSize = TextRenderer.MeasureText(g, badge, badgeFont, Size.Empty, TextFormatFlags.NoPadding);
                int badgeX = (int)(menuW - (HoverInset + 10) * k) - badgeSize.Width - e.Item.Bounds.X;
                int badgeY = (e.Item.Height - badgeSize.Height) / 2;
                TextRenderer.DrawText(g, badge, badgeFont, new Point(badgeX, badgeY), theme.SubText, TextFormatFlags.NoPadding);
            }
        }
        finally
        {
            boldFont?.Dispose();
        }

        if (isChecked)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float w = 3 * k, h = 14 * k;
            float center = e.Item.Height / 2f;
            var pill = new RectangleF((HoverInset + 6) * k - e.Item.Bounds.X, center - h / 2, w, h);
            using var path = TrayIconRenderer.RoundedRect(pill, w / 2);
            using var fill = new SolidBrush(theme.Accent);
            g.FillPath(fill, path);
            return;
        }

        string? glyph = e.Item.Tag switch
        {
            "open" => "\uE8A7",
            "panel" => "\uE9D9",
            "exit" => "\uE7E8",
            _ => null,
        };
        if (glyph is not null)
        {
            string iconFamily = Environment.OSVersion.Version.Build >= 22000 ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
            using var iconFont = new Font(iconFamily, 11f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            Color iconColor = e.Item.Tag switch
            {
                "open" => theme.Accent,
                "exit" when e.Item.Selected => Theme.Bad,
                _ => theme.SubText,
            };
            var iconRect = new Rectangle(
                (int)((HoverInset + 2) * k) - e.Item.Bounds.X,
                0,
                (int)(16 * k),
                e.Item.Height);
            TextRenderer.DrawText(g, glyph, iconFont, iconRect, iconColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    private static Color Blend(Color a, Color b, double amount) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * amount),
        (int)(a.G + (b.G - a.G) * amount),
        (int)(a.B + (b.B - a.B) * amount));

    // The gap between groups is the separator; no line is drawn.
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) { }
}
