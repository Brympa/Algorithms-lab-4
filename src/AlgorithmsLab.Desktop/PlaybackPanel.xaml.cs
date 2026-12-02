using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AlgorithmsLab.Domain;

namespace AlgorithmsLab.Desktop;

public partial class PlaybackPanel : UserControl
{
    private const int MaxHistory = 2000;
    private const int FullHistoryAtZeroDelay = 1000;

    private readonly object pauseGate = new();
    private readonly List<HistoryFrame> history = [];
    private CancellationTokenSource? cancellation;
    private CancellationTokenSource? replayCts;
    private TaskCompletionSource? finished;
    private StepJournal? journal;
    private RunState state = RunState.Idle;
    private int delay = 150;
    private bool paused;
    private bool replaying;
    private int permits;
    private bool closed;
    private int page;
    private bool follow = true;
    private int cursor = -1;
    private long liveComparisons;
    private long liveChanges;
    private long totalSteps;

    public PlaybackPanel() => InitializeComponent();

    public int Delay { set => DelaySlider.Value = value; }

    public void SetCompact(bool compact)
    {
        SurfaceBorder.Padding = compact ? new Thickness(12) : new Thickness(18);
        LogHost.Height = compact ? 248 : 324;
    }

    public void ClearHistory()
    {
        if (state == RunState.Running)
            return;

        CancelReplay();
        history.Clear();
        cursor = -1;
        state = RunState.Idle;
        UpdateControls();
    }

    internal async Task RunAsync<T>(Func<Action<SortStep, Func<Action<int>>>, CancellationToken, T> work, Action<T>? completed = null)
    {
        if (cancellation is not null)
            return;

        CancelReplay();
        using var source = new CancellationTokenSource();
        cancellation = source;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        finished = completion;
        var token = source.Token;
        using var cancelWake = token.Register(() =>
        {
            lock (pauseGate)
                Monitor.PulseAll(pauseGate);
        });

        try
        {
            journal?.Dispose();
            journal = null;
            journal = new();
            history.Clear();
            cursor = -1;
            follow = true;
            liveComparisons = liveChanges = totalSteps = 0;
            permits = 0;
            paused = false;
            replaying = false;
            state = RunState.Running;
            RefreshLog();
            UpdateControls();
            ShowStatus("Сортировка выполняется");

            var result = await Task.Run(() =>
            {
                var frameClock = Stopwatch.StartNew();
                var recorded = 0L;
                return work((step, captureSnapshot) =>
                {
                    var done = step.Kind == StepKind.Complete;
                    var manual = false;
                    lock (pauseGate)
                    {
                        while ((replaying || (paused && permits == 0)) && !token.IsCancellationRequested)
                            Monitor.Wait(pauseGate);

                        token.ThrowIfCancellationRequested();
                        manual = paused;
                        if (manual)
                            permits--;
                    }

                    var stepNumber = journal.Append(step);
                    Interlocked.Exchange(ref totalSteps, stepNumber);
                    if (step.Kind == StepKind.Compare)
                        liveComparisons++;
                    if (step.Kind is StepKind.Swap or StepKind.Write)
                        liveChanges++;

                    var cmp = liveComparisons;
                    var chg = liveChanges;
                    var interval = Volatile.Read(ref delay);
                    var animMs = manual
                        ? 280
                        : interval > 0
                            ? Math.Clamp((int)(interval * 0.82), 45, 420)
                            : 0;

                    var shouldRecord = manual || interval > 0 || frameClock.ElapsedMilliseconds >= 33 ||
                                       step.Kind is StepKind.Start or StepKind.Complete ||
                                       recorded < FullHistoryAtZeroDelay;

                    if (shouldRecord)
                    {
                        recorded++;
                        var render = captureSnapshot();
                        var frame = new HistoryFrame(step, render, cmp, chg, stepNumber);
                        Dispatcher.Invoke(() =>
                        {
                            if (closed)
                                return;

                            var wasAtHead = cursor == history.Count - 1;
                            history.Add(frame);
                            if (history.Count > MaxHistory)
                            {
                                history.RemoveAt(0);
                                if (cursor > 0)
                                    cursor--;
                            }

                            if (!paused || wasAtHead)
                            {
                                cursor = history.Count - 1;
                                follow = true;
                                ShowFrame(cursor, animMs);
                            }

                            UpdateControls();
                        }, DispatcherPriority.Background, done ? CancellationToken.None : token);
                        frameClock.Restart();
                    }

                    if (!manual && interval > 0 && !done)
                    {
                        var deadline = Environment.TickCount64 + interval;
                        lock (pauseGate)
                        {
                            while (!paused && !replaying && !token.IsCancellationRequested)
                            {
                                var remaining = (int)(deadline - Environment.TickCount64);
                                if (remaining <= 0)
                                    break;
                                Monitor.Wait(pauseGate, remaining);
                            }
                        }
                    }
                }, token);
            }, token);

            if (!closed)
            {
                state = RunState.Completed;
                completed?.Invoke(result);
                ShowStatus("Сортировка завершена");
            }
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            if (!closed)
            {
                state = RunState.Stopped;
                ShowStatus("Сортировка остановлена");
            }
        }
        catch (Exception error)
        {
            if (!closed)
            {
                state = RunState.Stopped;
                ShowStatus(error.Message, error: true);
            }
        }
        finally
        {
            CancelReplay();
            cancellation = null;
            lock (pauseGate)
            {
                paused = false;
                replaying = false;
                permits = 0;
            }
            if (closed)
                journal?.Dispose();
            else
            {
                RefreshLog();
                UpdateControls();
            }
            finished = null;
            completion.SetResult();
        }
    }

    private void DelayChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        Volatile.Write(ref delay, (int)e.NewValue);

    private async void TogglePause(object sender, RoutedEventArgs e)
    {
        if (state != RunState.Running)
            return;

        if (!paused)
        {
            CancelReplay(pauseAfter: true);
            UpdateControls();
            UpdateStepStatus();
            return;
        }

        if (cursor + 1 < history.Count)
        {
            await ReplayBufferedThenResumeAsync();
            return;
        }

        lock (pauseGate)
        {
            paused = false;
            replaying = false;
            permits = 0;
            Monitor.PulseAll(pauseGate);
        }
        UpdateControls();
        ShowStatus("Сортировка выполняется");
    }

    private async Task ReplayBufferedThenResumeAsync()
    {
        CancelReplay();
        var localCts = new CancellationTokenSource();
        replayCts = localCts;
        lock (pauseGate)
        {
            paused = false;
            replaying = true;
            permits = 0;
        }
        UpdateControls();
        ShowStatus("Сортировка выполняется");

        try
        {
            while (cursor + 1 < history.Count && !localCts.IsCancellationRequested && !closed && state == RunState.Running)
            {
                cursor++;
                var interval = Volatile.Read(ref delay);
                var animMs = interval > 0 ? Math.Clamp((int)(interval * 0.82), 45, 420) : 0;
                if (interval > 0 || cursor == history.Count - 1)
                {
                    follow = true;
                    ShowFrame(cursor, animMs);
                    UpdateControls();
                }

                if (interval > 0)
                    await Task.Delay(interval, localCts.Token);
            }

            if (!localCts.IsCancellationRequested && !closed && state == RunState.Running)
            {
                lock (pauseGate)
                {
                    replaying = false;
                    paused = false;
                    Monitor.PulseAll(pauseGate);
                }
                UpdateControls();
            }
        }
        catch (OperationCanceledException)
        {
            // Прервано паузой, шагом назад или остановкой.
        }
        finally
        {
            if (ReferenceEquals(replayCts, localCts))
                replayCts = null;
            localCts.Dispose();
        }
    }

    private void StepBack(object sender, RoutedEventArgs e)
    {
        if (history.Count == 0 || cursor <= 0)
            return;

        CancelReplay(pauseAfter: true);
        cursor--;
        follow = true;
        ShowFrame(cursor, animationMs: 0);
        UpdateControls();
        UpdateStepStatus();
    }

    private void StepOnce(object sender, RoutedEventArgs e)
    {
        CancelReplay(pauseAfter: true);
        if (cursor + 1 < history.Count)
        {
            cursor++;
            follow = true;
            ShowFrame(cursor, animationMs: 280);
            UpdateControls();
            UpdateStepStatus();
            return;
        }

        if (state == RunState.Running)
        {
            lock (pauseGate)
            {
                paused = true;
                replaying = false;
                permits = 1;
                Monitor.PulseAll(pauseGate);
            }
            UpdateControls();
        }
    }

    private void StopRun(object sender, RoutedEventArgs e)
    {
        CancelReplay();
        Pause.IsEnabled = Back.IsEnabled = Single.IsEnabled = Stop.IsEnabled = false;
        Cancel();
    }

    private void CancelReplay(bool pauseAfter = false)
    {
        lock (pauseGate)
        {
            if (pauseAfter && state == RunState.Running)
            {
                paused = true;
                permits = 0;
            }
            replaying = false;
            Monitor.PulseAll(pauseGate);
        }

        if (replayCts is not null)
        {
            replayCts.Cancel();
            replayCts = null;
        }
    }

    private void Cancel()
    {
        lock (pauseGate)
        {
            replaying = false;
            cancellation?.Cancel();
            Monitor.PulseAll(pauseGate);
        }
    }

    public Task CloseAsync()
    {
        closed = true;
        CancelReplay();
        if (finished is { } completion)
        {
            Cancel();
            return completion.Task;
        }

        journal?.Dispose();
        return Task.CompletedTask;
    }

    public void ShowStatus(string message, bool error = false)
    {
        Status.Text = message;
        Status.SetResourceReference(TextBlock.ForegroundProperty, error ? "Danger" : "Muted");
    }

    private void ShowFrame(int index, int animationMs)
    {
        if (index < 0 || index >= history.Count)
            return;

        var frame = history[index];
        frame.Render(animationMs);
        RefreshLog(frame);
        if (state == RunState.Running && paused)
            UpdateStepStatus();
    }

    private void UpdateStepStatus()
    {
        if (cursor < 0 || cursor >= history.Count)
            return;

        var frame = history[cursor];
        var shown = frame.LogStepCount;
        var total = Math.Max(Interlocked.Read(ref totalSteps), shown);
        if (state == RunState.Running)
            ShowStatus($"Пауза · шаг {shown:N0} из {total:N0}");
        else if (state == RunState.Completed)
            ShowStatus(cursor == history.Count - 1
                ? "Сортировка завершена"
                : $"Завершено · шаг {shown:N0} из {total:N0}");
        else if (state == RunState.Stopped)
            ShowStatus(cursor == history.Count - 1
                ? "Сортировка остановлена"
                : $"Остановлено · шаг {shown:N0} из {total:N0}");
    }

    private void UpdateControls()
    {
        var running = state == RunState.Running;
        Pause.Content = running && paused ? "Дальше" : "Пауза";
        Pause.IsEnabled = running;
        Stop.IsEnabled = running;
        Back.IsEnabled = cursor > 0;
        Single.IsEnabled = (running && paused) || (!running && cursor + 1 < history.Count);
    }

    private void TurnPage(object sender, RoutedEventArgs e)
    {
        var delta = ((Button)sender).Tag as string == "1" ? 1 : -1;
        page += delta;
        follow = false;
        RefreshLog();
        follow = !NextPage.IsEnabled;
    }

    private void RefreshLog(HistoryFrame? activeFrame = null)
    {
        var frame = activeFrame ?? (cursor >= 0 && cursor < history.Count ? history[cursor] : null);
        var displayedComparisons = frame?.Comparisons ?? liveComparisons;
        var displayedChanges = frame?.Changes ?? liveChanges;
        Comparisons.Text = displayedComparisons.ToString("N0");
        Changes.Text = displayedChanges.ToString("N0");
        if (journal is null)
            return;

        var limit = frame?.LogStepCount;
        var view = journal.Read(follow ? int.MaxValue : page, limit);
        page = view.Page;
        LogList.ItemsSource = view.Lines;
        EmptyLog.Visibility = view.PageCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageLabel.Text = view.PageCount == 0 ? "0 / 0" : $"{page + 1:N0} / {view.PageCount:N0}";
        BackPage.IsEnabled = page > 0;
        NextPage.IsEnabled = page + 1 < view.PageCount;
    }

    private enum RunState { Idle, Running, Completed, Stopped }

    private sealed record HistoryFrame(SortStep Step, Action<int> Render, long Comparisons, long Changes, long LogStepCount);
}
