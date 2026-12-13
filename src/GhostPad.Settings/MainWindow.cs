using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace GhostPad.Settings;

public sealed partial class MainWindow : Window
{
    private GhostPadClient? _client;
    private readonly Dictionary<Guid, ControllerCard> _cards = [];
    private readonly DispatcherQueueTimer _timer;
    private CancellationTokenSource? _test;
    private bool _busy, _closed;
    private int _columns;
    private int _layoutCount = -1;

    public MainWindow()
    {
        InitializeComponent();
        Title = "GhostPad";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "GhostPad.ico"));
        AppWindow.Resize(new(1180, 860));
        SystemBackdrop = new MicaBackdrop();
        Navigation.SelectedItem = ControllersItem;
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(2);
        _timer.Tick += async (_, _) => { if (!_busy && !_closed) await RunAsync(RefreshAsync); };
        _timer.Start();
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) _test?.Cancel();
        };
        Closed += async (_, _) =>
        {
            _closed = true; _timer.Stop(); _test?.Cancel();
            if (!_busy && _client != null) await _client.DisposeAsync();
        };
        DispatcherQueue.TryEnqueue(async () => await RunAsync(RefreshAsync));
    }

    private async Task EnsureClientAsync()
    {
        if (_client != null) return;
        var client = new GhostPadClient();
        try { await client.ConnectAsync(); _client = client; }
        catch { await client.DisposeAsync(); throw; }
    }
    private async Task RefreshAsync()
    {
        await EnsureClientAsync();
        var controllers = await _client!.ListAsync();
        foreach (var id in _cards.Keys.Except(controllers.Select(c => c.Id)).ToArray())
        {
            ControllerGrid.Children.Remove(_cards[id]);
            _cards.Remove(id);
        }
        foreach (var controller in controllers)
        {
            if (_cards.TryGetValue(controller.Id, out var card)) card.Update(controller);
            else
            {
                card = new(this, controller);
                _cards.Add(controller.Id, card);
                ControllerGrid.Children.Add(card);
            }
            card.SetBusy(_busy);
        }
        if (_layoutCount != _cards.Count) ArrangeCards();
        EmptyState.Visibility = controllers.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        BrokerStatus.Text = "Broker connected";
        BrokerIcon.Glyph = "\uE73E";
        ControllerSummary.Text = $"{controllers.Count(c => c.Connected)} connected  /  {controllers.Length} of 4 configured";
        DiagnosticStatus.Text = $"Broker connected. {controllers.Length} saved controller configuration(s).\nLast checked: {DateTime.Now:T}";
        AddButton.IsEnabled = !_busy && controllers.Length < 4;
    }

    private void ArrangeCards()
    {
        var columns = ControllerGrid.ActualWidth >= 860 ? 2 : 1;
        _layoutCount = _cards.Count;
        if (_columns != columns)
        {
            _columns = columns;
            ControllerGrid.ColumnDefinitions.Clear();
            for (int column = 0; column < columns; column++)
                ControllerGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        }
        ControllerGrid.RowDefinitions.Clear();
        for (int row = 0; row < (_cards.Count + columns - 1) / columns; row++)
            ControllerGrid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var index = 0;
        foreach (var card in _cards.Values)
        {
            Grid.SetRow(card, index / columns);
            Grid.SetColumn(card, index % columns);
            card.VerticalAlignment = VerticalAlignment.Top;
            index++;
        }
    }

    private void ControllerGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if ((e.NewSize.Width >= 860 ? 2 : 1) != _columns) ArrangeCards();
    }

    private void Navigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = (args.SelectedItem as NavigationViewItem)?.Tag as string ?? "controllers";
        ControllersPage.Visibility = page == "controllers" ? Visibility.Visible : Visibility.Collapsed;
        DiagnosticsPage.Visibility = page == "diagnostics" ? Visibility.Visible : Visibility.Collapsed;
        AboutPage.Visibility = page == "about" ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = page switch { "diagnostics" => "Diagnostics", "about" => "About GhostPad", _ => "Controllers" };
        PageSubtitle.Text = page switch
        {
            "diagnostics" => "Connection details, runtime information, and preview limitations.",
            "about" => "A small, local bridge between your software and Windows games.",
            _ => "Your virtual controllers, ready when you need them."
        };
    }

    private async void Add_Click(object sender, RoutedEventArgs e) =>
        await RunActionAsync(async client =>
        {
            var controllers = await client.ListAsync();
            var number = 1;
            while (controllers.Any(c => c.Name == $"Controller {number}")) number++;
            await client.CreateAsync($"Controller {number}");
        }, "Adding controller...");

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await RunAsync(async () =>
        {
            if (_client != null) await _client.DisposeAsync();
            _client = null;
            await RefreshAsync();
        }, clearError: true);

    internal Task RunActionAsync(Func<GhostPadClient, Task> action, string status) =>
        RunAsync(async () =>
        {
            BrokerStatus.Text = status;
            await EnsureClientAsync();
            await action(_client!);
            await RefreshAsync();
        }, clearError: true);

    internal Task TestInputAsync(Guid id, GamepadState state) =>
        RunActionAsync(async client =>
        {
            using var cancellation = new CancellationTokenSource();
            _test = cancellation;
            try
            {
                await using var writer = await client.AcquireAsync(id);
                await writer.SubmitAsync(state);
                try { await Task.Delay(500, cancellation.Token); }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                finally { await writer.ResetAsync(); }
            }
            finally { _test = null; }
        }, "Testing input...");

    private async Task RunAsync(Func<Task> action, bool clearError = false)
    {
        if (_busy || _closed) return;
        _busy = true;
        BusyRing.Visibility = Visibility.Visible;
        BusyRing.IsActive = true;
        RefreshButton.IsEnabled = false;
        AddButton.IsEnabled = false;
        foreach (var card in _cards.Values) card.SetBusy(true);
        try
        {
            await action();
            if (clearError) ErrorBar.IsOpen = false;
        }
        catch (Exception ex)
        {
            ErrorBar.Title = "Something needs attention";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
            System.Diagnostics.Trace.TraceError(ex.ToString());
            App.LogFailure(ex);
            if (ex is IOException && _client != null)
            {
                await _client.DisposeAsync(); _client = null;
                BrokerStatus.Text = "Broker unavailable";
                BrokerIcon.Glyph = "\uE783";
                DiagnosticStatus.Text = $"Broker unavailable.\n{ex.Message}";
            }
        }
        finally
        {
            _busy = false;
            BusyRing.IsActive = false;
            BusyRing.Visibility = Visibility.Collapsed;
            RefreshButton.IsEnabled = true;
            AddButton.IsEnabled = _client != null && _cards.Count < 4;
            foreach (var card in _cards.Values) card.SetBusy(false);
            if (_closed && _client != null) await _client.DisposeAsync();
        }
    }
}
