using H.NotifyIcon;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using GhostPad.Updates;

namespace GhostPad.Settings;

public sealed partial class MainWindow : Window
{
    private const double TwoColumnWidth = 680;
    private GhostPadClient? _client;
    private readonly Dictionary<Guid, ControllerCard> _cards = [];
    private readonly DispatcherQueueTimer _timer;
    private readonly TaskbarIcon _trayIcon;
    private CancellationTokenSource? _test;
    private TaskCompletionSource? _actionCompletion;
    private bool _busy, _closed;
    private bool _exitRequested, _allowClose;
    private readonly HttpClient _updateHttp = new() { Timeout = TimeSpan.FromMinutes(10) };
    private CancellationTokenSource _updateCancellation = new();
    private readonly Version _version;
    private readonly GitHubUpdateClient _updater;
    private GhostPadUpdate? _availableUpdate;
    private Task? _updateTask;
    private ContentDialog? _updateDialog;
    private bool _updateBusy;
    private DateTimeOffset _nextUpdateCheck;
    private int _columns;
    private int _layoutCount = -1;

    public MainWindow()
    {
        InitializeComponent();
        var assemblyVersion = typeof(MainWindow).Assembly.GetName().Version!;
        _version = new(assemblyVersion.Major, assemblyVersion.Minor, assemblyVersion.Build);
        _updater = new(_updateHttp);
        AppVersionText.Text = $"Version {_version}";
        Title = "GhostPad";
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "GhostPad.ico");
        AppWindow.SetIcon(iconPath);
        AppWindow.Resize(new(940, 640));
        SystemBackdrop = new MicaBackdrop();
        Navigation.SelectedItem = ControllersItem;
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(2);
        _timer.Tick += async (_, _) =>
        {
            if (!_updateBusy && !_exitRequested && DateTimeOffset.UtcNow >= _nextUpdateCheck)
                _updateTask = CheckForUpdatesAsync();
            if (!_busy && !_closed) await RunAsync(RefreshAsync);
        };
        _timer.Start();
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) _test?.Cancel();
        };
        var showCommand = new XamlUICommand { Label = "Open GhostPad" };
        showCommand.ExecuteRequested += (_, _) => ShowWindow();
        var exitCommand = new XamlUICommand { Label = "Exit GhostPad" };
        exitCommand.ExecuteRequested += async (_, _) => await ExitAsync();
        var trayMenu = new MenuFlyout();
        trayMenu.Items.Add(new MenuFlyoutItem { Text = "Open GhostPad", Command = showCommand });
        trayMenu.Items.Add(new MenuFlyoutSeparator());
        trayMenu.Items.Add(new MenuFlyoutItem { Text = "Exit GhostPad", Command = exitCommand });
        _trayIcon = new TaskbarIcon
        {
            Icon = new System.Drawing.Icon(iconPath),
            ToolTipText = "GhostPad",
            LeftClickCommand = showCommand,
            NoLeftClickDelay = true,
            ContextFlyout = trayMenu
        };
        _trayIcon.ForceCreate(enablesEfficiencyMode: false);
        Closed += (_, e) =>
        {
            if (!_allowClose)
            {
                e.Handled = true;
                _test?.Cancel();
                AppWindow.Hide();
                return;
            }
            _closed = true; _timer.Stop(); _test?.Cancel();
        };
        DispatcherQueue.TryEnqueue(async () => await RunAsync(RefreshAsync));
        DispatcherQueue.TryEnqueue(() => _updateTask = CheckForUpdatesAsync());
    }

    private void ShowWindow()
    {
        if (_closed) return;
        AppWindow.Show();
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter &&
            presenter.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized)
            presenter.Restore();
        Activate();
    }

    private async Task ExitAsync(string? installerPath = null)
    {
        if (_exitRequested || _closed) return;
        _exitRequested = true;
        _timer.Stop();
        _test?.Cancel();
        _updateDialog?.Hide();
        _updateCancellation.Cancel();
        try
        {
            if (installerPath == null && _updateTask != null) await _updateTask;
            if (_actionCompletion != null) await _actionCompletion.Task;
            if (_client != null)
            {
                await _client.DisposeAsync();
                _client = null;
            }
            if (installerPath != null)
            {
                var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value
                    ?? throw new InvalidOperationException("Unable to determine the authorized Windows user SID.");
                var log = Path.Combine(Path.GetDirectoryName(installerPath)!, "setup.log");
                var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(installerPath)
                {
                    UseShellExecute = true,
                    Arguments = $"/UserSid={sid} /LOG=\"{log}\""
                }) ?? throw new InvalidOperationException("Windows did not start the update installer.");
                process.Dispose();
            }
        }
        catch (Exception ex)
        {
            App.LogFailure(ex);
            System.Diagnostics.Trace.TraceError(ex.ToString());
            _exitRequested = false;
            _updateCancellation.Dispose();
            _updateCancellation = new();
            _timer.Start();
            ShowWindow();
            ErrorBar.Title = "Unable to exit GhostPad";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
            return;
        }
        _trayIcon.Dispose();
        _updateHttp.Dispose();
        _updateCancellation.Dispose();
        _allowClose = true;
        Close();
        Application.Current.Exit();
    }

    private void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (!_updateBusy && !_exitRequested) _updateTask = CheckForUpdatesAsync();
    }

    private async Task CheckForUpdatesAsync()
    {
        if (_updateBusy || _exitRequested) return;
        _nextUpdateCheck = DateTimeOffset.UtcNow.AddHours(6);
        _updateBusy = true;
        CheckUpdatesButton.IsEnabled = false;
        InstallUpdateButton.IsEnabled = false;
        UpdateStatus.Text = "Checking GitHub for updates...";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_updateCancellation.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            _availableUpdate = await _updater.CheckAsync(_version, timeout.Token);
            if (_exitRequested) return;
            UpdateBar.IsOpen = _availableUpdate != null;
            if (_availableUpdate != null)
            {
                UpdateBar.Title = $"GhostPad {_availableUpdate.Version} is available";
                UpdateBar.Message = "Install the update when you are ready. Administrator approval is required.";
                UpdateStatus.Text = $"Update available: {_availableUpdate.Version}.";
            }
            else UpdateStatus.Text = "No newer stable release is available.";
        }
        catch (OperationCanceledException) when (_exitRequested) { }
        catch (Exception ex)
        {
            App.LogFailure(ex);
            if (!_exitRequested) UpdateStatus.Text = $"Unable to check for updates: {ex.Message}";
        }
        finally
        {
            _updateBusy = false;
            if (!_exitRequested)
            {
                CheckUpdatesButton.IsEnabled = true;
                InstallUpdateButton.IsEnabled = _availableUpdate != null;
            }
        }
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updateBusy || _exitRequested || _availableUpdate == null) return;
        var update = _availableUpdate;
        _updateBusy = true;
        CheckUpdatesButton.IsEnabled = false;
        InstallUpdateButton.IsEnabled = false;
        try
        {
            _updateDialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = $"Install GhostPad {update.Version}?",
                Content = "GhostPad will download and verify the release checksum, then close settings and open the unsigned setup executable. " +
                    "Windows requires administrator approval. Installing restarts the broker and temporarily disconnects controllers. " +
                    "Keep the authorized user SID shown by setup unchanged.",
                PrimaryButtonText = "Download and install",
                CloseButtonText = "Not now"
            };
            var result = await _updateDialog.ShowAsync();
            _updateDialog = null;
            if (result == ContentDialogResult.Primary && !_exitRequested)
            {
                _updateTask = DownloadAndInstallAsync(update);
                await _updateTask;
            }
        }
        catch (Exception ex)
        {
            App.LogFailure(ex);
            if (!_exitRequested)
            {
                UpdateBar.IsOpen = true;
                UpdateBar.Title = "Unable to install update";
                UpdateBar.Message = ex.Message;
            }
        }
        finally
        {
            _updateDialog = null;
            _updateBusy = false;
            if (!_exitRequested)
            {
                CheckUpdatesButton.IsEnabled = true;
                InstallUpdateButton.IsEnabled = _availableUpdate != null;
            }
        }
    }

    private async Task DownloadAndInstallAsync(GhostPadUpdate update)
    {
        try
        {
            UpdateBar.Title = $"Downloading GhostPad {update.Version}";
            UpdateBar.Message = "Downloading and verifying the installer SHA-256 checksum...";
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GhostPad", "Updates", Guid.NewGuid().ToString("N"));
            var installer = await _updater.DownloadAsync(update, folder, _updateCancellation.Token);
            await ExitAsync(installer);
        }
        catch (OperationCanceledException) when (_exitRequested) { }
        catch (Exception ex)
        {
            App.LogFailure(ex);
            if (!_exitRequested)
            {
                UpdateBar.IsOpen = true;
                UpdateBar.Title = "Unable to install update";
                UpdateBar.Message = ex.Message;
            }
        }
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
            var chatPadEnabled = await _client.IsChatPadEnabledAsync(controller.Id);
            if (_cards.TryGetValue(controller.Id, out var card)) card.Update(controller, chatPadEnabled);
            else
            {
                card = new(this, controller, chatPadEnabled);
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
        var columns = ControllerGrid.ActualWidth >= TwoColumnWidth ? 2 : 1;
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
        if ((e.NewSize.Width >= TwoColumnWidth ? 2 : 1) != _columns) ArrangeCards();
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
            "diagnostics" => "Connection and provider details.",
            "about" => "Local controller automation.",
            _ => "Manage your virtual controllers."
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
        if (_busy || _closed || _exitRequested) return;
        _busy = true;
        _actionCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
            _actionCompletion.TrySetResult();
            _actionCompletion = null;
            BusyRing.IsActive = false;
            BusyRing.Visibility = Visibility.Collapsed;
            RefreshButton.IsEnabled = true;
            AddButton.IsEnabled = _client != null && _cards.Count < 4;
            foreach (var card in _cards.Values) card.SetBusy(false);
        }
    }
}
