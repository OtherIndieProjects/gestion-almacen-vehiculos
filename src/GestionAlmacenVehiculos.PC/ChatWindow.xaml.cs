using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using GestionAlmacenVehiculos.Shared.Dtos;
using GestionAlmacenVehiculos.Shared.Logi;

namespace GestionAlmacenVehiculos.PC;

public partial class ChatWindow : Window
{
    private readonly LogiClient _client;
    private readonly LogiChatHub _hub;
    private readonly ObservableCollection<ChatChannelDto> _channels = [];
    private readonly ObservableCollection<ChatMessageDto> _messages = [];
    private readonly HashSet<Guid> _seenMessageIds = [];
    private Guid? _activeChannelId;
    private bool _sending;

    public ChatWindow(LogiClient client, LogiChatHub hub)
    {
        InitializeComponent();
        _client = client;
        _hub = hub;
        ChannelList.ItemsSource = _channels;
        MessageList.ItemsSource = _messages;
        ApplyPermissionGates();
        _hub.MessageReceived += OnMessageReceived;
        Loaded += async (_, _) => await LoadAsync();
        // No Unsubscribe al cerrar: StartSession mantiene todos los canales para toasts/badges.
        Closed += (_, _) => _hub.MessageReceived -= OnMessageReceived;
    }

    private void ApplyPermissionGates()
    {
        var canPost = _client.CanChatPost && !_sending;
        var canUsers = _client.CanReadUsers && _client.CanChatPost;
        ComposeBox.IsEnabled = canPost;
        SendButton.IsEnabled = canPost;
        OpenDmButton.IsEnabled = canUsers;
        UserCombo.IsEnabled = canUsers;
        OpenDmButton.Visibility = canUsers ? Visibility.Visible : Visibility.Collapsed;
        UserCombo.Visibility = canUsers ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task LoadAsync()
    {
        try
        {
            if (!_client.CanChatRead)
            {
                MessageBox.Show(this, "Sin permiso Chat.Read.", "Chat", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!_hub.IsConnected)
                await _hub.StartSessionAsync();
            RefreshHubStatus();

            var channels = await _client.GetChatChannelsAsync();
            _channels.Clear();
            foreach (var c in channels.OrderBy(c => c.Kind).ThenBy(c => c.Title))
                _channels.Add(c);

            if (_client.CanReadUsers && _client.CanChatPost)
            {
                var users = await _client.GetUsersAsync();
                var floor = (await _client.ListFloorPresenceAsync())
                    .Select(row => row.UserId)
                    .ToHashSet();
                UserCombo.ItemsSource = users
                    .Where(u => u.Id != _client.UserId && u.IsActive && floor.Contains(u.Id))
                    .OrderBy(u => u.DisplayName)
                    .ToList();
            }

            var global = _channels.FirstOrDefault(c => c.Code == "global");
            if (global is not null)
                ChannelList.SelectedItem = global;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Chat", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshHubStatus();
        }
    }

    private void RefreshHubStatus()
    {
        if (_hub.IsConnected)
            HubStatusText.Text = "Hub en vivo conectado.";
        else if (!string.IsNullOrWhiteSpace(_hub.LastError))
            HubStatusText.Text = $"Hub no conectado ({_hub.LastError}). Historial REST disponible.";
        else
            HubStatusText.Text = "Hub no conectado. Historial REST disponible.";
    }

    private async void ChannelList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ChannelList.SelectedItem is not ChatChannelDto channel) return;
        try
        {
            // Solo historial REST del canal activo; no quitar suscripciones del hub (toasts).
            _activeChannelId = channel.Id;
            ChannelTitle.Text = channel.Title;
            await _hub.SubscribeAsync(channel.Id);
            var rows = await _client.GetChatMessagesAsync(channel.Id);
            _messages.Clear();
            _seenMessageIds.Clear();
            foreach (var m in rows.OrderBy(m => m.CreatedUtc))
                TryAddMessage(m);
            await _client.MarkChatReadAsync(channel.Id);
            channel.UnreadCount = 0;
            ChannelList.Items.Refresh();
            if (_messages.Count > 0)
                MessageList.ScrollIntoView(_messages[^1]);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Chat", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void LoadOlder_Click(object sender, RoutedEventArgs e)
    {
        if (_activeChannelId is not Guid channelId || _messages.Count == 0) return;
        try
        {
            var oldest = _messages[0].CreatedUtc;
            var older = await _client.GetChatMessagesAsync(channelId, beforeUtc: oldest);
            var ordered = older.OrderBy(m => m.CreatedUtc).ToList();
            var insertAt = 0;
            foreach (var m in ordered)
            {
                if (_seenMessageIds.Add(m.Id))
                {
                    _messages.Insert(insertAt, m);
                    insertAt++;
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Chat", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OpenDm_Click(object sender, RoutedEventArgs e)
    {
        if (!_client.CanChatPost)
        {
            MessageBox.Show(this, "Sin permiso Chat.Post.", "Chat", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (UserCombo.SelectedItem is not UserDto user) return;
        try
        {
            var channel = await _client.OpenDirectChatAsync(user.Id);
            await _hub.SubscribeAsync(channel.Id);
            if (_channels.All(c => c.Id != channel.Id))
                _channels.Insert(0, channel);
            ChannelList.SelectedItem = _channels.First(c => c.Id == channel.Id);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Chat", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (!_client.CanChatPost)
        {
            MessageBox.Show(this, "Sin permiso Chat.Post.", "Chat", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_sending || _activeChannelId is not Guid channelId) return;
        var body = ComposeBox.Text?.Trim() ?? "";
        if (body.Length == 0) return;
        _sending = true;
        ApplyPermissionGates();
        try
        {
            var created = await _client.PostChatMessageAsync(channelId, body, "vehiculos");
            ComposeBox.Text = "";
            if (TryAddMessage(created))
                MessageList.ScrollIntoView(created);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Chat", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _sending = false;
            ApplyPermissionGates();
        }
    }

    private void OnMessageReceived(ChatMessageDto message)
    {
        Dispatcher.Invoke(() =>
        {
            if (_activeChannelId == message.ChannelId && TryAddMessage(message))
                MessageList.ScrollIntoView(message);
        });
    }

    private bool TryAddMessage(ChatMessageDto message)
    {
        if (!_seenMessageIds.Add(message.Id))
            return false;
        _messages.Add(message);
        return true;
    }
}
