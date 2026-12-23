using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;

namespace GhostPad.Settings;

public sealed partial class ControllerCard : UserControl
{
    private readonly MainWindow _window;
    private ControllerInfo _controller;
    private bool _chatPadEnabled;
    private bool _updating, _busy;

    public ControllerCard(MainWindow window, ControllerInfo controller, bool chatPadEnabled)
    {
        _window = window;
        _controller = controller;
        InitializeComponent();
        Update(controller, chatPadEnabled, true);
    }

    public void Update(ControllerInfo controller, bool chatPadEnabled, bool initialize = false)
    {
        var draftUnchanged = NameBox.Text == _controller.Name && AutoConnectBox.IsChecked == _controller.AutoConnect;
        var chatPadDraftUnchanged = ChatPadBox.IsChecked == _chatPadEnabled;
        _controller = controller;
        _chatPadEnabled = chatPadEnabled;
        _updating = true;
        try
        {
            if (initialize || draftUnchanged)
            {
                NameBox.Text = controller.Name;
                AutoConnectBox.IsChecked = controller.AutoConnect;
            }
            if (initialize || chatPadDraftUnchanged) ChatPadBox.IsChecked = chatPadEnabled;
            ControllerName.Text = controller.Name;
            ControllerId.Text = controller.Id.ToString();
            ConnectedBadge.Visibility = controller.Connected ? Visibility.Visible : Visibility.Collapsed;
            DisconnectedBadge.Visibility = controller.Connected ? Visibility.Collapsed : Visibility.Visible;
            WriterStatus.Text = controller.HasWriter ? "Automation active" : "No active writer";
            ConnectionButton.Content = controller.Connected ? "Disconnect" : "Connect";
            AutomationProperties.SetName(ConnectionButton, $"{ConnectionButton.Content}: {controller.Name}");
            AutomationProperties.SetName(NameBox, $"Name for {controller.Name}");
            ControllerError.Message = controller.Error;
            ControllerError.IsOpen = !string.IsNullOrEmpty(controller.Error);
            UpdateActions();
        }
        finally { _updating = false; }
    }

    public void SetBusy(bool busy)
    {
        _busy = busy;
        UpdateActions();
    }

    private void UpdateActions()
    {
        ConnectionButton.IsEnabled = !_busy;
        ResetButton.IsEnabled = !_busy && _controller.Connected && !_controller.HasWriter;
        DeleteButton.IsEnabled = !_busy && !_controller.Connected;
        SaveButton.IsEnabled = !_busy &&
            (NameBox.Text != _controller.Name || AutoConnectBox.IsChecked != _controller.AutoConnect);
        ChatPadBox.IsEnabled = !_busy && !_controller.Connected;
        SaveChatPadButton.IsEnabled = !_busy && !_controller.Connected && ChatPadBox.IsChecked != _chatPadEnabled;
        var canTest = !_busy && _controller.Connected && !_controller.HasWriter;
        foreach (var button in new[] { TestAButton, TestDPadButton, TestStickButton, TestTriggersButton })
            button.IsEnabled = canTest;
        TestHint.Text = _controller.HasWriter
            ? "Testing is unavailable while an automation writer owns this device."
            : !_controller.Connected
                ? "Connect this controller to test input."
                : "Each test lasts 500 ms and releases on focus loss.";
    }

    private void Draft_Changed(object sender, RoutedEventArgs e)
    {
        if (!_updating && SaveButton != null) UpdateActions();
    }

    private async void Connection_Click(object sender, RoutedEventArgs e) =>
        await _window.RunActionAsync(async client =>
        {
            if (_controller.Connected) await client.DisconnectControllerAsync(_controller.Id);
            else await client.ConnectControllerAsync(_controller.Id);
        }, _controller.Connected ? "Disconnecting controller..." : "Connecting controller...");

    private async void Save_Click(object sender, RoutedEventArgs e) =>
        await _window.RunActionAsync(client => client.ConfigureAsync(_controller.Id, NameBox.Text, AutoConnectBox.IsChecked == true), "Saving changes...");

    private async void SaveChatPad_Click(object sender, RoutedEventArgs e) =>
        await _window.RunActionAsync(client => client.ConfigureChatPadAsync(_controller.Id, ChatPadBox.IsChecked == true), "Saving chat pad setting...");

    private async void Reset_Click(object sender, RoutedEventArgs e) =>
        await _window.RunActionAsync(client => client.ResetAsync(_controller.Id), "Resetting input...");

    private async void Delete_Click(object sender, RoutedEventArgs e) =>
        await _window.RunActionAsync(client => client.DeleteAsync(_controller.Id), "Deleting controller...");

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        var state = (((Button)sender).Tag as string) switch
        {
            "a" => new GamepadState(Buttons: Buttons.South),
            "dpad" => new GamepadState(DPad: DPad.Up),
            "stick" => new GamepadState(LeftX: .5f),
            "triggers" => new GamepadState(LeftTrigger: 1, RightTrigger: 1),
            _ => throw new InvalidOperationException("Unknown test control.")
        };
        await _window.TestInputAsync(_controller.Id, state);
    }
}
