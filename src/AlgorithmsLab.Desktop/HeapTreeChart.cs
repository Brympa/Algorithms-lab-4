using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using AlgorithmsLab.Domain;

namespace AlgorithmsLab.Desktop;

public sealed class HeapTreeChart : FrameworkElement
{
    public const int MaxVisibleNodes = 31;

    private static readonly Typeface Digits = new("Consolas");
    private static readonly Typeface BoldDigits = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private readonly Stopwatch animClock = new();
    private int[] values = [];
    private SortStep step = new(StepKind.Start, "");
    private int lower;
    private int upper = -1;
    private bool animatingSwap;
    private double animDurationMs;
    private double animProgress = 1;

    public HeapTreeChart()
    {
        Unloaded += (_, _) => StopAnimation();
    }

    public string SummaryText
    {
        get
        {
            if (values.Length == 0)
                return "";

            var heapSize = step.Kind == StepKind.Complete
                ? 0
                : step.Kind == StepKind.Start
                    ? values.Length
                    : Math.Clamp(upper - lower + 1, 0, values.Length);

            var baseText = step.Kind == StepKind.Complete
                ? $"Отсортировано: {values.Length}"
                : heapSize < values.Length
                    ? $"В куче: {heapSize} из {values.Length} · готово: {values.Length - heapSize}"
                    : $"В куче: {values.Length} из {values.Length}";

            return values.Length > MaxVisibleNodes
                ? $"{baseText} · показаны верхние {MaxVisibleNodes}"
                : baseText;
        }
    }

    internal void Draw(int[] items, SortStep frame, int animationMs = 0, int? activeLower = null, int? activeUpper = null)
    {
        StopAnimation();
        values = (int[])items.Clone();
        step = frame;

        if (activeLower is { } explicitLower && activeUpper is { } explicitUpper)
            (lower, upper) = (explicitLower, explicitUpper);
        else if (step.Kind is StepKind.Start or StepKind.Complete)
            (lower, upper) = (0, values.Length - 1);
        else if (step.RangeStart >= 0)
            (lower, upper) = (step.RangeStart, step.RangeEnd);

        var visibleCount = Math.Min(values.Length, MaxVisibleNodes);
        if (frame.Kind == StepKind.Swap &&
            animationMs > 0 &&
            frame.First >= 0 && frame.Second >= 0 &&
            frame.First != frame.Second &&
            frame.First < visibleCount && frame.Second < visibleCount)
        {
            animatingSwap = true;
            animDurationMs = animationMs;
            animProgress = 0;
            animClock.Restart();
            CompositionTarget.Rendering += OnRendering;
        }
        else
        {
            animProgress = 1;
        }

        InvalidateVisual();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!animatingSwap)
            return;

        var raw = Math.Clamp(animClock.Elapsed.TotalMilliseconds / animDurationMs, 0, 1);
        animProgress = EaseInOutCubic(raw);
        InvalidateVisual();

        if (raw >= 1)
            StopAnimation();
    }

    private void StopAnimation()
    {
        if (!animatingSwap)
            return;

        animatingSwap = false;
        animProgress = 1;
        animClock.Stop();
        CompositionTarget.Rendering -= OnRendering;
    }

    private static double EaseInOutCubic(double t) =>
        t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;

    protected override void OnRender(DrawingContext graphics)
    {
        base.OnRender(graphics);
        var visibleCount = Math.Min(values.Length, MaxVisibleNodes);
        if (visibleCount == 0 || ActualWidth < 80 || ActualHeight < 70)
            return;

        var levels = BitOperations.Log2((uint)visibleCount) + 1;
        var bottomLevelSlots = 1 << (levels - 1);

        const double padX = 14;
        const double topLabelSpace = 18;
        const double bottomLabelSpace = 16;
        var usableWidth = Math.Max(40, ActualWidth - padX * 2);
        var innerHeight = Math.Max(30, ActualHeight - topLabelSpace - bottomLabelSpace);

        var maxRadiusByWidth = usableWidth / (bottomLevelSlots * 2.35);
        var maxRadiusByHeight = levels > 1
            ? innerHeight / (2.0 + (levels - 1) * 2.55)
            : innerHeight * 0.35;
        var radius = Math.Clamp(Math.Min(maxRadiusByWidth, maxRadiusByHeight), 10, 19);

        var padTop = topLabelSpace + radius;
        var padBottom = bottomLabelSpace + radius;
        var usableHeight = Math.Max(1, ActualHeight - padTop - padBottom);
        var levelStep = levels > 1 ? usableHeight / (levels - 1) : 0;

        var positions = new Point[visibleCount];
        for (var i = 0; i < visibleCount; i++)
        {
            var level = BitOperations.Log2((uint)(i + 1));
            var slots = 1 << level;
            var offsetInLevel = i - (slots - 1);
            var x = padX + (offsetInLevel + 0.5) * (usableWidth / slots);
            var y = levels == 1 ? ActualHeight / 2 : padTop + level * levelStep;
            positions[i] = new Point(x, y);
        }

        var culture = CultureInfo.CurrentCulture;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var borderBrush = BrushFor("Border");
        var barBrush = BrushFor("Bar");
        var dimBrush = BrushFor("DimBar");
        var accentBrush = BrushFor("Accent");
        var compareBrush = BrushFor("Compare");
        var changeBrush = BrushFor("Change");
        var textBrush = BrushFor("Text");
        var mutedBrush = BrushFor("Muted");
        var subtleBrush = BrushFor("Subtle");
        var cardBrush = BrushFor("Card");
        var accentPanelBrush = BrushFor("AccentPanel");
        var comparePanelBrush = BrushFor("ComparePanel");
        var changePanelBrush = BrushFor("ChangePanel");

        var isComplete = step.Kind == StepKind.Complete;
        var isStart = step.Kind == StepKind.Start;

        bool InHeap(int idx) => isComplete || isStart || (idx >= lower && idx <= upper);

        // 1. Рёбра дерева (родитель → потомок).
        var activeEdgePen = new Pen(borderBrush, 1.5);
        var detachedEdgePen = new Pen(dimBrush, 1.2) { DashStyle = DashStyles.Dot };
        var compareEdgePen = new Pen(compareBrush, 2.2);
        var swapEdgePen = new Pen(changeBrush, 2.3);

        for (var child = 1; child < visibleCount; child++)
        {
            var parent = (child - 1) / 2;
            var p1 = positions[parent];
            var p2 = positions[child];
            var bothInHeap = InHeap(parent) && InHeap(child);

            Pen edgePen;
            var isDirectActionEdge =
                (step.First == parent && step.Second == child) ||
                (step.First == child && step.Second == parent);

            if (isDirectActionEdge && step.Kind == StepKind.Compare)
                edgePen = compareEdgePen;
            else if (isDirectActionEdge && step.Kind == StepKind.Swap)
                edgePen = swapEdgePen;
            else if (bothInHeap)
                edgePen = activeEdgePen;
            else
                edgePen = detachedEdgePen;

            if (!bothInHeap && !isDirectActionEdge)
            {
                graphics.PushOpacity(0.45);
                graphics.DrawLine(edgePen, p1, p2);
                graphics.Pop();
            }
            else
            {
                graphics.DrawLine(edgePen, p1, p2);
            }
        }

        // Если сравниваются два потомка одного родителя (child и child + 1), соединим их тонкой дугой сравнения.
        if (step.Kind == StepKind.Compare &&
            step.First >= 1 && step.Second >= 1 &&
            step.First < visibleCount && step.Second < visibleCount &&
            (step.First - 1) / 2 == (step.Second - 1) / 2)
        {
            var pA = positions[step.First];
            var pB = positions[step.Second];
            var siblingPen = new Pen(compareBrush, 1.6) { DashStyle = DashStyles.Dash };
            graphics.DrawLine(siblingPen, pA, pB);
        }

        var hasSwapPair = step.Kind == StepKind.Swap &&
                          step.First >= 0 && step.Second >= 0 &&
                          step.First != step.Second &&
                          step.First < visibleCount && step.Second < visibleCount;

        // 2. Индексы слотов (#1, #2, ...) фиксированы под узлами.
        var indexFontSize = radius <= 13 ? 8.5 : 9.5;
        for (var i = 0; i < visibleCount; i++)
        {
            var pos = positions[i];
            var isAction = i == step.First || i == step.Second;
            var idxBrush = isAction ? textBrush : InHeap(i) ? subtleBrush : mutedBrush;
            var idxText = Format((i + 1).ToString(culture), indexFontSize, idxBrush, radius * 2.4, bold: isAction);
            var opacity = InHeap(i) || isAction ? 1.0 : 0.45;
            if (opacity < 1)
                graphics.PushOpacity(opacity);
            graphics.DrawText(idxText, new(pos.X - idxText.Width / 2, pos.Y + radius + 2));
            if (opacity < 1)
                graphics.Pop();
        }

        // Подпись вершины кучи (корень).
        if (visibleCount > 0)
        {
            var rootPos = positions[0];
            var rootLabel = isComplete ? "Готово" : "Корень";
            var rootBrush = step.Kind == StepKind.Phase && step.First == 0 || isComplete ? accentBrush : subtleBrush;
            var rootText = Format(rootLabel, 9.5, rootBrush, 60, bold: step.Kind == StepKind.Phase && step.First == 0);
            graphics.DrawText(rootText, new(rootPos.X - rootText.Width / 2, Math.Max(1, rootPos.Y - radius - rootText.Height - 4)));
        }

        // 3. Неподвижные узлы.
        for (var i = 0; i < visibleCount; i++)
        {
            if (hasSwapPair && (i == step.First || i == step.Second))
                continue;

            DrawNode(i, positions[i], isSwapping: false);
        }

        // 4. Обменивающиеся узлы с плавной анимацией перелёта по дуге.
        if (hasSwapPair)
        {
            var t = animatingSwap ? animProgress : 1;
            var pFirst = positions[step.First];
            var pSecond = positions[step.Second];

            // Пунктирная дуга обмена между узлами.
            var mid = new Point((pFirst.X + pSecond.X) / 2, (pFirst.Y + pSecond.Y) / 2);
            var dx = pSecond.X - pFirst.X;
            var dy = pSecond.Y - pFirst.Y;
            var dist = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            var nx = -dy / dist;
            var ny = dx / dist;
            var bend = Math.Clamp(dist * 0.16, 10, 26);

            var arcPen = new Pen(changeBrush, 1.5) { DashStyle = DashStyles.Dot };
            var arc = new StreamGeometry();
            using (var ctx = arc.Open())
            {
                ctx.BeginFigure(pFirst, false, false);
                ctx.QuadraticBezierTo(new(mid.X + nx * bend, mid.Y + ny * bend), pSecond, true, false);
            }
            arc.Freeze();
            graphics.DrawGeometry(null, arcPen, arc);

            // values уже содержит переставленные значения:
            // узел step.First летит из pSecond -> pFirst,
            // узел step.Second летит из pFirst -> pSecond.
            var offset = animatingSwap ? Math.Sin(t * Math.PI) * bend : 0;
            var pos1 = new Point(Lerp(pSecond.X, pFirst.X, t) + nx * offset, Lerp(pSecond.Y, pFirst.Y, t) + ny * offset);
            var pos2 = new Point(Lerp(pFirst.X, pSecond.X, t) - nx * offset * 0.7, Lerp(pFirst.Y, pSecond.Y, t) - ny * offset * 0.7);

            DrawNode(step.First, pos1, isSwapping: true);
            DrawNode(step.Second, pos2, isSwapping: true);
        }

        static double Lerp(double a, double b, double t) => a + (b - a) * t;

        void DrawNode(int idx, Point center, bool isSwapping)
        {
            var inHeap = InHeap(idx);
            var isAction = idx == step.First || idx == step.Second;

            Brush fill;
            Brush strokeBrush;
            Brush valueBrush;
            double strokeWidth = 1.6;
            DashStyle? dash = null;
            double opacity = 1.0;

            if (isAction && step.Kind == StepKind.Compare)
            {
                fill = comparePanelBrush;
                strokeBrush = compareBrush;
                valueBrush = compareBrush;
                strokeWidth = 2.2;
            }
            else if (isAction && step.Kind is StepKind.Swap or StepKind.Write)
            {
                fill = changePanelBrush;
                strokeBrush = changeBrush;
                valueBrush = changeBrush;
                strokeWidth = isSwapping ? 2.4 : 2.1;
            }
            else if (isAction && step.Kind == StepKind.Phase)
            {
                fill = accentPanelBrush;
                strokeBrush = accentBrush;
                valueBrush = accentBrush;
                strokeWidth = 2.2;
            }
            else if (isComplete)
            {
                fill = accentPanelBrush;
                strokeBrush = accentBrush;
                valueBrush = accentBrush;
                strokeWidth = 1.8;
            }
            else if (inHeap)
            {
                fill = cardBrush;
                strokeBrush = barBrush;
                valueBrush = textBrush;
            }
            else
            {
                fill = cardBrush;
                strokeBrush = dimBrush;
                valueBrush = mutedBrush;
                strokeWidth = 1.3;
                dash = DashStyles.Dash;
                opacity = 0.42;
            }

            if (opacity < 1)
                graphics.PushOpacity(opacity);

            var pen = new Pen(strokeBrush, strokeWidth);
            if (dash is not null)
                pen.DashStyle = dash;

            graphics.DrawEllipse(fill, pen, center, radius, radius);

            var text = values[idx].ToString(culture);
            var fontSize = radius >= 18 ? 12 : radius >= 14 ? 10.5 : 9.5;
            if (text.Length >= 4)
                fontSize = Math.Max(8, fontSize - 1.5);

            var formatted = Format(text, fontSize, valueBrush, radius * 1.9, bold: isAction || idx == 0 || isComplete);
            graphics.DrawText(formatted, new(center.X - formatted.Width / 2, center.Y - formatted.Height / 2));

            if (opacity < 1)
                graphics.Pop();
        }

        FormattedText Format(string value, double size, Brush brush, double limit, bool bold = false) =>
            new(value, culture, FlowDirection.LeftToRight, bold ? BoldDigits : Digits, size, brush, dpi)
            {
                MaxTextWidth = Math.Max(1, limit),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis
            };
    }

    private Brush BrushFor(string key) => (Brush)FindResource(key);
}
