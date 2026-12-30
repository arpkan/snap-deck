using System;
using System.Collections.Generic;
using System.Linq;

namespace SnapDeck
{
    internal readonly record struct CardBox(string Id, double X, double Y, double W, double H)
    {
        public double Right => X + W;
        public double Bottom => Y + H;
    }

    /// <summary>
    /// Pure geometry for the ⊞ All Docked board: cards sit in columns and stack upwards with one gap
    /// between them. No WPF state, so --selftest can cover it directly.
    /// </summary>
    internal static class CanvasLayout
    {
        public const double Gap = 8.0;
        public const double MinColumnWidth = 180.0;

        public static double Below(CardBox c) => c.Bottom + Gap;

        /// <summary>Nearest column for a left edge, keeping a card that spans several columns on the board.</summary>
        public static int ColumnAt(double x, double columnWidth, int cols, int span) =>
            Math.Clamp((int)Math.Round(x / (columnWidth + Gap)), 0, Math.Max(0, cols - span));

        public static bool SharesColumn(CardBox a, CardBox b) =>
            a.X < b.Right + Gap - 0.01 && b.X < a.Right + Gap - 0.01;

        /// <summary>True when two cards overlap or sit closer than the gap.</summary>
        public static bool Conflicts(CardBox a, CardBox b) =>
            SharesColumn(a, b) && a.Y < b.Bottom + Gap - 0.01 && b.Y < a.Bottom + Gap - 0.01;

        public static bool HasConflicts(IReadOnlyList<CardBox> cards)
        {
            for (int i = 0; i < cards.Count; i++)
                for (int j = i + 1; j < cards.Count; j++)
                    if (Conflicts(cards[i], cards[j])) return true;
            return false;
        }

        /// <summary>
        /// Stacks cards upwards in their columns. Y only decides the order, so cards close any gap above
        /// them, never overlap, never change column and never trade places when one of them changes height.
        /// </summary>
        public static List<CardBox> Stack(IEnumerable<CardBox> cards) =>
            Settle(cards.OrderBy(c => c.Y).ThenBy(c => c.X).ThenBy(c => c.Id, StringComparer.OrdinalIgnoreCase));

        /// <summary>
        /// Inserts a card into a stacked board. It goes beneath each card in its columns whose middle its top
        /// edge has passed, and above the rest.
        /// </summary>
        public static List<CardBox> Place(CardBox card, IReadOnlyList<CardBox> others)
        {
            bool IsAbove(CardBox o) => SharesColumn(card, o) && card.Y > o.Y + o.H / 2;
            double top = others.Where(IsAbove).Select(Below).DefaultIfEmpty(0).Max();

            // A wide card can land level with a taller card in its second column: that one goes beneath it
            double Order(CardBox o) => SharesColumn(card, o) && !IsAbove(o) ? Math.Max(top, o.Y) : o.Y;

            return Settle(others
                .Select(o => (Box: o, Key: Order(o), Rank: 1))
                .Append((Box: card, Key: top, Rank: 0))
                .OrderBy(e => e.Key).ThenBy(e => e.Rank).ThenBy(e => e.Box.Y).ThenBy(e => e.Box.X)
                .Select(e => e.Box));
        }

        private static List<CardBox> Settle(IEnumerable<CardBox> ordered)
        {
            var placed = new List<CardBox>();
            foreach (var card in ordered)
                placed.Add(card with { Y = placed.Where(p => SharesColumn(card, p)).Select(Below).DefaultIfEmpty(0).Max() });
            return placed;
        }
    }
}
