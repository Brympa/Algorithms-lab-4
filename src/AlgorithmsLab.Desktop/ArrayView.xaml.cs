using System.Windows;
using System.Windows.Controls;
using AlgorithmsLab.Application;
using AlgorithmsLab.Domain;

namespace AlgorithmsLab.Desktop;

public partial class ArrayView : UserControl
{
    private const int MinimumGenerated = 4;
    private const int MaximumGenerated = 256;
    private const int MaximumLength = MaximumGenerated;
    private readonly ArraySorting sorting = new();
    private bool isCompact;

    private readonly MethodChoice[] choices =
    [
        new("SelectSort · выбором", "Сортировка выбором", "O(n²)",
            "Находим самое маленькое из оставшихся чисел и ставим его на первое свободное место.", new SelectSort()),
        new("InsertSort · вставками", "Сортировка вставками", "O(n²)",
            "Берём следующее число и перемещаем его влево с помощью обменов на своё место среди уже упорядоченных чисел.", new InsertSort()),
        new("HeapSort · пирамидальная", "Пирамидальная сортировка", "O(n log n)",
            "Строим кучу с самым большим числом наверху. Переносим это число в конец и повторяем.", new HeapSort()),
        new("QuickSort · Хоара", "Быстрая сортировка Хоара", "O(n log n) в среднем",
            "Выбираем опорный элемент (Pivot), переносим меньшие числа влево, большие вправо и повторяем для каждой части.", new QuickSort())
    ];

    public ArrayView()
    {
        InitializeComponent();
        Method.ItemsSource = choices;
        Method.SelectedIndex = 0;
    }

    private bool IsHeapSortSelected => Method?.SelectedItem is MethodChoice { Algorithm: HeapSort };

    private void SelectMethod(object sender, SelectionChangedEventArgs e)
    {
        if (Method.SelectedItem is not MethodChoice choice)
            return;

        ChartTitle.Text = choice.Title;
        Complexity.Text = choice.Complexity;
        Stage.Text = "Как это работает";
        Explanation.Text = choice.Explanation;
        UpdateHeapTreeLayout();
        Playback?.ClearHistory();
        UpdatePreview();
    }

    private void UpdateHeapTreeLayout()
    {
        if (HeapTreePanel is null || ChartHost is null || HeapTreeHost is null)
            return;

        var showTree = IsHeapSortSelected;
        HeapTreePanel.Visibility = showTree ? Visibility.Visible : Visibility.Collapsed;
        ChartHost.Height = isCompact
            ? (showTree ? 180 : 220)
            : (showTree ? 235 : 325);
        HeapTreeHost.Height = isCompact ? 205 : 250;
    }

    private void PreviewNumbers(object sender, TextChangedEventArgs e)
    {
        Playback?.ClearHistory();
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (Chart is null || Numbers is null)
            return;

        try
        {
            var values = ArraySorting.Parse(Numbers.Text);
            if (values.Length <= MaximumLength)
            {
                var startStep = new SortStep(StepKind.Start, "");
                Chart.Draw(values, startStep);
                if (IsHeapSortSelected && HeapTree is not null)
                {
                    HeapTree.Draw(values, startStep);
                    HeapTreeInfo.Text = HeapTree.SummaryText;
                }
            }
        }
        catch (FormatException)
        {
            // Незаконченный ввод не мешает редактированию.
        }
    }

    private void Generate(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(Count.Text, out var count) || count is < MinimumGenerated or > MaximumGenerated)
        {
            Playback.ShowStatus($"Введите количество элементов от {MinimumGenerated} до {MaximumGenerated}.", error: true);
            return;
        }

        Numbers.Text = string.Join("  ", Enumerable.Range(0, count).Select(_ => Random.Shared.Next(10, 100)));
        Playback.ShowStatus($"Новый массив готов · элементов {count}");
    }

    private async void Start(object sender, RoutedEventArgs e)
    {
        int[] input;
        try
        {
            input = ArraySorting.Parse(Numbers.Text);
            if (input.Length is < 1 or > MaximumLength)
                throw new FormatException($"Введите от 1 до {MaximumLength} целых чисел.");
        }
        catch (FormatException error)
        {
            Playback.ShowStatus(error.Message, error: true);
            return;
        }

        var choice = (MethodChoice)Method.SelectedItem;
        var showTree = choice.Algorithm is HeapSort;
        Inputs.IsEnabled = false;
        try
        {
            await Playback.RunAsync((report, token) =>
            {
                var stage = choice.Title;
                var rangeLower = 0;
                var rangeUpper = input.Length - 1;
                return sorting.Run(input, choice.Algorithm, (step, values) =>
                {
                    stage = step.Label ?? stage;
                    if (step.Kind is StepKind.Start or StepKind.Complete)
                        (rangeLower, rangeUpper) = (0, values.Length - 1);
                    else if (step.RangeStart >= 0)
                        (rangeLower, rangeUpper) = (step.RangeStart, step.RangeEnd);

                    var stageText = stage;
                    var lower = rangeLower;
                    var upper = rangeUpper;
                    report(step, () =>
                    {
                        var snapshot = (int[])values.Clone();
                        return animMs =>
                        {
                            Chart.Draw(snapshot, step, animMs, lower, upper);
                            if (showTree)
                            {
                                HeapTree.Draw(snapshot, step, animMs, lower, upper);
                                HeapTreeInfo.Text = HeapTree.SummaryText;
                            }
                            Stage.Text = stageText;
                            Explanation.Text = step.Message;
                        };
                    });
                }, token);
            });
        }
        finally
        {
            Inputs.IsEnabled = true;
        }
    }

    public void SetCompact(bool compact)
    {
        isCompact = compact;
        TitleText.FontSize = compact ? 22 : 36;
        TitleText.LineHeight = compact ? 28 : 44;
        SubtitleText.FontSize = compact ? 12.5 : 14;
        SubtitleText.Margin = compact ? new Thickness(0, 3, 0, 10) : new Thickness(0, 7, 0, 20);
        InputsCard.Padding = compact ? new Thickness(12) : new Thickness(18);
        InputsCard.Margin = compact ? new Thickness(0, 0, 0, 10) : new Thickness(0, 0, 0, 16);
        ChartCard.Padding = compact ? new Thickness(12) : new Thickness(18);
        UpdateHeapTreeLayout();
        SplitGapColumn.Width = new GridLength(compact ? 10 : 15);
        PlaybackColumn.Width = new GridLength(compact ? 238 : 292);
        Playback.SetCompact(compact);

        if (compact)
        {
            NumbersCol.Width = new GridLength(1, GridUnitType.Star);
            InputGap1.Width = new GridLength(10);
            MethodCol.Width = new GridLength(0);
            InputGap2.Width = new GridLength(0);

            Grid.SetRow(NumbersGroup, 0);
            Grid.SetColumn(NumbersGroup, 0);
            Grid.SetColumnSpan(NumbersGroup, 5);

            Grid.SetRow(MethodGroup, 1);
            Grid.SetColumn(MethodGroup, 0);
            MethodGroup.Margin = new Thickness(0, 8, 0, 0);

            Grid.SetRow(ActionsGroup, 1);
            Grid.SetColumn(ActionsGroup, 4);
            ActionsGroup.Margin = new Thickness(0, 8, 0, 0);
        }
        else
        {
            NumbersCol.Width = new GridLength(1.7, GridUnitType.Star);
            InputGap1.Width = new GridLength(12);
            MethodCol.Width = new GridLength(1.12, GridUnitType.Star);
            InputGap2.Width = new GridLength(12);

            Grid.SetRow(NumbersGroup, 0);
            Grid.SetColumn(NumbersGroup, 0);
            Grid.SetColumnSpan(NumbersGroup, 1);

            Grid.SetRow(MethodGroup, 0);
            Grid.SetColumn(MethodGroup, 2);
            MethodGroup.Margin = new Thickness(0);

            Grid.SetRow(ActionsGroup, 0);
            Grid.SetColumn(ActionsGroup, 4);
            ActionsGroup.Margin = new Thickness(0);
        }
    }

    public void RefreshTheme()
    {
        Chart.InvalidateVisual();
        HeapTree.InvalidateVisual();
    }
    public Task CloseAsync() => Playback.CloseAsync();

    private sealed record MethodChoice(string Menu, string Title, string Complexity, string Explanation, IComparisonSort Algorithm)
    {
        public override string ToString() => Menu;
    }
}
