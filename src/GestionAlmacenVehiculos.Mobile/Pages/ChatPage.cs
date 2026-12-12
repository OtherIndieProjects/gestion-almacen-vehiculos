using System.Collections.ObjectModel;
using GestionAlmacenVehiculos.Mobile.Services;
using GestionAlmacenVehiculos.Shared.Dtos;
using GestionAlmacenVehiculos.Shared.Logi;

namespace GestionAlmacenVehiculos.Mobile.Pages;

public sealed class ChatPage : ContentPage
{
    private readonly LogiClient _logi;
    private readonly LogiChatHub _hub;
    private readonly ApiClient _api;
    private readonly ObservableCollection<ChatChannelDto> _channels = [];
    private readonly ObservableCollection<string> _messageLines = [];
    private readonly List<ChatMessageDto> _messages = [];
    private readonly HashSet<Guid> _seenMessageIds = [];
    private readonly Picker _channelPicker = new() { Title = "Canal" };
    private readonly Picker _userPicker = new() { Title = "Usuario (DM)" };
    private readonly ListView _messageList = new()
    {
        HasUnevenRows = true,
        RowHeight = -1,
        HeightRequest = 320,
        ItemTemplate = new DataTemplate(() =>
        {
            var label = new Label
            {
                FontSize = 13,
                LineBreakMode = LineBreakMode.WordWrap,
                Margin = new Thickness(4, 2),
            };
            label.SetBinding(Label.TextProperty, ".");
            return new ViewCell { View = label };
        }),
    };
    private readonly Editor _compose = new() { Placeholder = "Mensaje...", AutoSize = EditorAutoSizeOption.TextChanges, HeightRequest = 72 };
    private readonly Button _sendBtn = new() { Text = "Enviar", BackgroundColor = Color.FromArgb("#0F766E") };
    private readonly Button _dmBtn = new() { Text = "Abrir privado", BackgroundColor = Color.FromArgb("#64748B") };
    private readonly Button _olderBtn = new() { Text = "Cargar anteriores", BackgroundColor = Color.FromArgb("#94A3B8") };
    private readonly Label _status = new() { TextColor = Color.FromArgb("#5C6B73"), FontSize = 12 };
    private List<UserDto> _users = [];
    private Guid? _activeChannelId;
    private bool _busy;
    private bool _sending;

    public ChatPage(LogiClient logi, LogiChatHub hub, ApiClient api)
    {
        _logi = logi;
        _hub = hub;
        _api = api;
        Title = "Chat";
        _messageList.ItemsSource = _messageLines;

        _channelPicker.SelectedIndexChanged += async (_, _) => await OnChannelSelectedAsync();
        _sendBtn.Clicked += async (_, _) => await SendAsync();
        _dmBtn.Clicked += async (_, _) => await OpenDmAsync();
        _olderBtn.Clicked += async (_, _) => await LoadOlderAsync();

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16,
                Spacing = 10,
                Children =
                {
                    new Label { Text = "Canales", FontAttributes = FontAttributes.Bold },
                    _channelPicker,
                    _userPicker,
                    _dmBtn,
                    _olderBtn,
                    _messageList,
                    _compose,
                    _sendBtn,
                    _status,
                }
            }
        };

        Appearing += async (_, _) =>
        {
            _api.ChatPageVisible = true;
            await LoadAsync();
        };
        Disappearing += (_, _) =>
        {
            _api.ChatPageVisible = false;
            _hub.MessageReceived -= OnMessageReceived;
            // No Unsubscribe: la sesión del hub sigue para notificaciones locales.
        };
    }

    private void ApplyPermissionGates()
    {
        var canPost = _logi.CanChatPost && !_sending;
        var canUsers = _logi.CanReadUsers && _logi.CanChatPost;
        _compose.IsEnabled = canPost;
        _sendBtn.IsEnabled = canPost;
        _dmBtn.IsVisible = canUsers;
        _userPicker.IsVisible = canUsers;
    }

    private async Task LoadAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            ApplyPermissionGates();
            if (!_logi.IsAuthenticated || !_logi.CanChatRead)
            {
                _status.Text = "Sin permiso Chat.Read.";
                return;
            }

            _hub.MessageReceived -= OnMessageReceived;
            _hub.MessageReceived += OnMessageReceived;
            if (!_hub.IsConnected)
            {
                try { await _hub.StartSessionAsync(); }
                catch (Exception ex) { _status.Text = $"Hub: {ex.Message}"; }
            }

            var channels = await _logi.GetChatChannelsAsync();
            _channels.Clear();
            foreach (var c in channels.OrderBy(c => c.Kind).ThenBy(c => c.Title))
                _channels.Add(c);
            _channelPicker.ItemsSource = _channels.Select(c => c.ListLabel).ToList();

            if (_logi.CanReadUsers && _logi.CanChatPost)
            {
                var floor = (await _logi.ListFloorPresenceAsync())
                    .Select(row => row.UserId)
                    .ToHashSet();
                _users = (await _logi.GetUsersAsync())
                    .Where(u => u.Id != _logi.UserId && u.IsActive && floor.Contains(u.Id))
                    .OrderBy(u => u.DisplayName)
                    .ToList();
                _userPicker.ItemsSource = _users.Select(u => u.DisplayName).ToList();
            }

            var globalIdx = _channels.ToList().FindIndex(c => c.Code == "global");
            if (globalIdx >= 0)
                _channelPicker.SelectedIndex = globalIdx;

            if (_hub.IsConnected)
                _status.Text = "Conectado al hub de chat.";
            else if (!string.IsNullOrWhiteSpace(_hub.LastError))
                _status.Text = $"Sin hub ({_hub.LastError}); solo historial REST.";
            else
                _status.Text = "Sin hub; solo historial REST.";
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task OnChannelSelectedAsync()
    {
        if (_channelPicker.SelectedIndex < 0 || _channelPicker.SelectedIndex >= _channels.Count) return;
        var channel = _channels[_channelPicker.SelectedIndex];
        try
        {
            // Solo historial REST del canal activo; no quitar suscripciones del hub (toasts).
            _activeChannelId = channel.Id;
            await _hub.SubscribeAsync(channel.Id);
            var rows = await _logi.GetChatMessagesAsync(channel.Id);
            _messageLines.Clear();
            _messages.Clear();
            _seenMessageIds.Clear();
            foreach (var m in rows.OrderBy(m => m.CreatedUtc))
                TryAddMessage(m);
            await _logi.MarkChatReadAsync(channel.Id);
            channel.UnreadCount = 0;
            _channelPicker.ItemsSource = _channels.Select(c => c.ListLabel).ToList();
            _channelPicker.SelectedIndex = _channels.ToList().FindIndex(c => c.Id == channel.Id);
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
    }

    private async Task LoadOlderAsync()
    {
        if (_activeChannelId is not Guid channelId || _messages.Count == 0) return;
        try
        {
            var oldest = _messages[0].CreatedUtc;
            var older = await _logi.GetChatMessagesAsync(channelId, beforeUtc: oldest);
            var ordered = older.OrderBy(m => m.CreatedUtc).ToList();
            var insertAt = 0;
            foreach (var m in ordered)
            {
                if (!_seenMessageIds.Add(m.Id)) continue;
                _messages.Insert(insertAt, m);
                _messageLines.Insert(insertAt, Format(m));
                insertAt++;
            }
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
    }

    private async Task OpenDmAsync()
    {
        if (!_logi.CanChatPost)
        {
            _status.Text = "Sin permiso Chat.Post.";
            return;
        }

        if (_userPicker.SelectedIndex < 0 || _userPicker.SelectedIndex >= _users.Count) return;
        try
        {
            var user = _users[_userPicker.SelectedIndex];
            var channel = await _logi.OpenDirectChatAsync(user.Id);
            await _hub.SubscribeAsync(channel.Id);
            if (_channels.All(c => c.Id != channel.Id))
                _channels.Insert(0, channel);
            _channelPicker.ItemsSource = _channels.Select(c => c.ListLabel).ToList();
            _channelPicker.SelectedIndex = _channels.ToList().FindIndex(c => c.Id == channel.Id);
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
    }

    private async Task SendAsync()
    {
        if (!_logi.CanChatPost)
        {
            _status.Text = "Sin permiso Chat.Post.";
            return;
        }

        if (_sending || _activeChannelId is not Guid channelId) return;
        var body = _compose.Text?.Trim() ?? "";
        if (body.Length == 0) return;
        _sending = true;
        ApplyPermissionGates();
        try
        {
            var created = await _logi.PostChatMessageAsync(channelId, body, "vehiculos");
            _compose.Text = "";
            TryAddMessage(created);
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
        finally
        {
            _sending = false;
            ApplyPermissionGates();
        }
    }

    private void OnMessageReceived(ChatMessageDto message)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_activeChannelId == message.ChannelId)
                TryAddMessage(message);
        });
    }

    private bool TryAddMessage(ChatMessageDto message)
    {
        if (!_seenMessageIds.Add(message.Id))
            return false;
        _messages.Add(message);
        _messageLines.Add(Format(message));
        return true;
    }

    private static string Format(ChatMessageDto m)
    {
        var app = string.IsNullOrWhiteSpace(m.ClientApp) ? "?" : m.ClientApp;
        return $"{m.AuthorUserName} [{app}] ({m.CreatedUtc.LocalDateTime:g}): {m.Body}";
    }
}
