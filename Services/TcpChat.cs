using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using BunnyApp.Data;
using BunnyApp.Models;

namespace BunnyApp.Services;

/// <summary>
/// Настройки TCP-чата. Читаются из %LocalAppData%\BunnyStudy\chat.json (необязательный файл):
/// { "Host": "127.0.0.1", "Port": 5055 }. Переменные окружения BUNNY_CHAT_HOST / BUNNY_CHAT_PORT
/// имеют приоритет. Если Host локальный, приложение само поднимает встроенный TCP-сервер.
/// </summary>
public sealed class ChatSettings
{
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5055;

    public bool IsLocal => Host is "127.0.0.1" or "localhost" or "::1" or "";

    public static ChatSettings Load()
    {
        var settings = new ChatSettings();

        try
        {
            var path = Path.Combine(AppPaths.DataDirectory, "chat.json");
            if (File.Exists(path))
            {
                var parsed = JsonSerializer.Deserialize<ChatSettings>(File.ReadAllText(path), ChatProtocol.JsonOptions);
                if (parsed is not null)
                {
                    if (!string.IsNullOrWhiteSpace(parsed.Host))
                        settings.Host = parsed.Host.Trim();
                    if (parsed.Port is > 0 and < 65536)
                        settings.Port = parsed.Port;
                }
            }
        }
        catch
        {
            // Некорректный файл настроек — работаем со значениями по умолчанию.
        }

        var envHost = Environment.GetEnvironmentVariable("BUNNY_CHAT_HOST");
        if (!string.IsNullOrWhiteSpace(envHost))
            settings.Host = envHost.Trim();

        var envPort = Environment.GetEnvironmentVariable("BUNNY_CHAT_PORT");
        if (int.TryParse(envPort, out var port) && port is > 0 and < 65536)
            settings.Port = port;

        return settings;
    }

    /// <summary>Сохраняет настройки в %LocalAppData%\BunnyStudy\chat.json, чтобы они применялись при следующем запуске.</summary>
    public static void Save(string host, int port)
    {
        var settings = new ChatSettings { Host = host, Port = port };
        var path = Path.Combine(AppPaths.DataDirectory, "chat.json");
        File.WriteAllText(path, JsonSerializer.Serialize(settings, ChatProtocol.JsonOptions));
    }
}

/// <summary>Одно сообщение протокола TCP-чата (одна строка JSON на кадр).</summary>
public sealed class ChatFrame
{
    public string Type { get; set; } = string.Empty;

    /// <summary>Уникальный идентификатор сообщения (для подтверждений доставки).</summary>
    public string? Uid { get; set; }

    public int RequestId { get; set; }
    public int AuthorId { get; set; }
    public string? AuthorEmail { get; set; }
    public string? AuthorName { get; set; }
    public string? RecipientEmail { get; set; }
    public string? Content { get; set; }
    public DateTime SentAt { get; set; }

    public bool Delivered { get; set; }

    /// <summary>Email клиента (hello / welcome).</summary>
    public string? Email { get; set; }

    public string? Name { get; set; }
    public int UserId { get; set; }

    /// <summary>Список email пользователей в сети (welcome / presence).</summary>
    public List<string>? Online { get; set; }

    public string? Info { get; set; }
}

public static class ChatProtocol
{
    public const int DefaultPort = 5055;
    public const int MaxContentLength = 2000;
    public const string ServerVersion = "Bunny TCP chat 1.0";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    public static string Serialize(ChatFrame frame) => JsonSerializer.Serialize(frame, JsonOptions);
}

/// <summary>
/// Встроенный TCP-сервер чата. Слушает порт (по умолчанию 5055), принимает несколько клиентов,
/// регистрирует их по email (кадр hello), пересылает сообщения и индикаторы набора текста
/// адресату, хранит очередь недоставленных сообщений и рассылает список пользователей в сети.
/// Один экземпляр приложения поднимает сервер, остальные подключаются к нему как клиенты.
/// </summary>
public sealed class ChatServer : IDisposable
{
    private const int MaxPendingPerUser = 200;

    private static readonly object Gate = new();
    private static ChatServer? _current;

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, ClientSession> _clients = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentQueue<ChatFrame>> _pending = new(StringComparer.OrdinalIgnoreCase);
    private int _disposed;

    private sealed class ClientSession
    {
        public required TcpClient Tcp { get; init; }
        public required StreamWriter Writer { get; init; }
        public required SemaphoreSlim WriteLock { get; init; }
        public string Email { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int UserId { get; set; }
    }

    private ChatServer(TcpListener listener, int port)
    {
        _listener = listener;
        Port = port;
    }

    public int Port { get; }

    /// <summary>Возвращает уже запущенный сервер этого процесса либо пытается занять порт.</summary>
    public static ChatServer? EnsureStarted(int port)
    {
        lock (Gate)
        {
            if (_current is not null)
                return _current;

            _current = TryStart(port);
            return _current;
        }
    }

    /// <summary>Останавливает сервер и освобождает статическую ссылку (если она указывает на него).</summary>
    public static void Release(ChatServer server)
    {
        lock (Gate)
        {
            if (ReferenceEquals(_current, server))
                _current = null;
        }

        server.Dispose();
    }

    private static ChatServer? TryStart(int port)
    {
        try
        {
            var listener = new TcpListener(IPAddress.Any, port);
            listener.Start(64);
            var server = new ChatServer(listener, port);
            _ = Task.Run(server.AcceptLoopAsync);
            return server;
        }
        catch (SocketException)
        {
            // Порт уже занят другим экземпляром приложения или другой программой.
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var tcp = await _listener.AcceptTcpClientAsync(_cts.Token);
                _ = Task.Run(() => HandleClientAsync(tcp));
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (SocketException) { }
    }

    private async Task HandleClientAsync(TcpClient tcp)
    {
        try
        {
            tcp.NoDelay = true;
        }
        catch
        {
            // Не критично.
        }

        var stream = tcp.GetStream();
        using var reader = new StreamReader(stream, new UTF8Encoding(false), false, 8192, leaveOpen: true);
        var writer = new StreamWriter(stream, new UTF8Encoding(false), 8192, leaveOpen: true)
        {
            AutoFlush = true,
            NewLine = "\n"
        };

        var session = new ClientSession
        {
            Tcp = tcp,
            Writer = writer,
            WriteLock = new SemaphoreSlim(1, 1)
        };

        var registered = false;
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(_cts.Token);
                if (line is null)
                    break;
                if (line.Length is 0 or > 64_000)
                    continue;

                ChatFrame? frame;
                try
                {
                    frame = JsonSerializer.Deserialize<ChatFrame>(line, ChatProtocol.JsonOptions);
                }
                catch (JsonException)
                {
                    continue;
                }

                if (frame is null)
                    continue;

                if (!registered)
                {
                    if (!string.Equals(frame.Type, "hello", StringComparison.OrdinalIgnoreCase) ||
                        string.IsNullOrWhiteSpace(frame.Email))
                    {
                        await SendAsync(session, new ChatFrame { Type = "error", Info = "Сначала отправьте кадр hello с email." });
                        break;
                    }

                    session.Email = frame.Email.Trim();
                    session.Name = frame.Name ?? string.Empty;
                    session.UserId = frame.UserId;

                    // Если этот же пользователь уже подключён (например, после перезапуска окна) — закрываем старое соединение.
                    if (_clients.TryGetValue(session.Email, out var previous) && !ReferenceEquals(previous, session))
                        CloseSession(previous);

                    _clients[session.Email] = session;
                    registered = true;

                    await SendAsync(session, new ChatFrame
                    {
                        Type = "welcome",
                        Email = session.Email,
                        Online = OnlineEmails(),
                        Info = ChatProtocol.ServerVersion
                    });
                    await BroadcastPresenceAsync();
                    await FlushPendingAsync(session);
                    continue;
                }

                switch ((frame.Type ?? string.Empty).ToLowerInvariant())
                {
                    case "message":
                        await RelayMessageAsync(session, frame);
                        break;

                    case "typing":
                        await RelayTypingAsync(session, frame);
                        break;

                    case "ping":
                        await SendAsync(session, new ChatFrame { Type = "pong" });
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            if (registered)
            {
                if (_clients.TryGetValue(session.Email, out var current) && ReferenceEquals(current, session))
                    _clients.TryRemove(session.Email, out _);

                CloseSession(session);
                await BroadcastPresenceAsync();
            }
            else
            {
                CloseSession(session);
            }
        }
    }

    private async Task RelayMessageAsync(ClientSession sender, ChatFrame frame)
    {
        var uid = string.IsNullOrWhiteSpace(frame.Uid) ? Guid.NewGuid().ToString("N") : frame.Uid.Trim();
        var recipient = (frame.RecipientEmail ?? string.Empty).Trim();
        var content = frame.Content ?? string.Empty;
        if (content.Length > ChatProtocol.MaxContentLength)
            content = content[..ChatProtocol.MaxContentLength];

        if (recipient.Length == 0 || content.Trim().Length == 0)
        {
            await SendAsync(sender, new ChatFrame
            {
                Type = "ack",
                Uid = uid,
                Delivered = false,
                Info = "Пустое сообщение или не указан получатель."
            });
            return;
        }

        var relay = new ChatFrame
        {
            Type = "message",
            Uid = uid,
            RequestId = frame.RequestId,
            AuthorId = sender.UserId != 0 ? sender.UserId : frame.AuthorId,
            AuthorEmail = sender.Email,
            AuthorName = string.IsNullOrWhiteSpace(sender.Name) ? frame.AuthorName : sender.Name,
            RecipientEmail = recipient,
            Content = content,
            SentAt = frame.SentAt == default ? DateTime.UtcNow : frame.SentAt
        };

        if (_clients.TryGetValue(recipient, out var target) && !ReferenceEquals(target, sender))
        {
            if (await SendAsync(target, relay))
            {
                await SendAsync(sender, new ChatFrame { Type = "ack", Uid = uid, Delivered = true });
                return;
            }
        }

        // Получатель не в сети: сохраняем сообщение в очередь и доставим, когда он подключится.
        var queue = _pending.GetOrAdd(recipient, _ => new ConcurrentQueue<ChatFrame>());
        while (queue.Count >= MaxPendingPerUser && queue.TryDequeue(out _))
        {
        }

        queue.Enqueue(relay);
        await SendAsync(sender, new ChatFrame { Type = "ack", Uid = uid, Delivered = false });
    }

    private async Task RelayTypingAsync(ClientSession sender, ChatFrame frame)
    {
        var recipient = (frame.RecipientEmail ?? string.Empty).Trim();
        if (recipient.Length == 0)
            return;

        if (_clients.TryGetValue(recipient, out var target) && !ReferenceEquals(target, sender))
        {
            await SendAsync(target, new ChatFrame
            {
                Type = "typing",
                RequestId = frame.RequestId,
                Email = sender.Email,
                Name = sender.Name,
                RecipientEmail = recipient
            });
        }
    }

    private async Task FlushPendingAsync(ClientSession session)
    {
        if (!_pending.TryRemove(session.Email, out var queue))
            return;

        while (queue.TryDequeue(out var frame))
        {
            if (!await SendAsync(session, frame))
                break;

            // Сообщение наконец доставлено — уведомляем отправителя, если он ещё в сети.
            var authorEmail = frame.AuthorEmail ?? string.Empty;
            if (authorEmail.Length > 0 &&
                _clients.TryGetValue(authorEmail, out var author) &&
                !ReferenceEquals(author, session))
            {
                await SendAsync(author, new ChatFrame { Type = "receipt", Uid = frame.Uid, Delivered = true });
            }
        }
    }

    private async Task BroadcastPresenceAsync()
    {
        var frame = new ChatFrame { Type = "presence", Online = OnlineEmails() };
        foreach (var session in _clients.Values.ToList())
            await SendAsync(session, frame);
    }

    private List<string> OnlineEmails() =>
        _clients.Keys.OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList();

    private static async Task<bool> SendAsync(ClientSession session, ChatFrame frame)
    {
        var json = ChatProtocol.Serialize(frame);
        try
        {
            await session.WriteLock.WaitAsync();
            try
            {
                await session.Writer.WriteLineAsync(json);
                await session.Writer.FlushAsync();
                return true;
            }
            finally
            {
                session.WriteLock.Release();
            }
        }
        catch
        {
            CloseSession(session);
            return false;
        }
    }

    private static void CloseSession(ClientSession session)
    {
        try
        {
            session.Tcp.Close();
        }
        catch
        {
            // Соединение уже закрыто.
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }

        foreach (var session in _clients.Values.ToList())
            CloseSession(session);
        _clients.Clear();
        _pending.Clear();
    }
}

/// <summary>
/// TCP-клиент чата. Подключается к серверу (локальному встроенному или удалённому из chat.json),
/// регистрируется кадром hello и обменивается строками JSON. При обрыве соединения
/// автоматически переподключается; если локальный сервер ещё не запущен — поднимает его.
/// События приходят из фонового потока, подписчики сами переключаются в UI-поток.
/// </summary>
public sealed class ChatClient : IDisposable
{
    private readonly ChatSettings _settings;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly object _sync = new();

    private CancellationTokenSource? _cts;
    private Task? _loop;
    private TcpClient? _tcp;
    private StreamWriter? _writer;
    private ChatServer? _ownedServer;
    private HashSet<string> _online = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _connected;
    private int _started;
    private User? _user;

    public ChatClient(ChatSettings settings)
    {
        _settings = settings;
    }

    public string Host => _settings.Host;
    public int Port => _settings.Port;
    public string EndpointText => $"{_settings.Host}:{_settings.Port}";
    public bool IsLocal => _settings.IsLocal;
    public bool IsConnected => _connected;

    public event Action? StateChanged;
    public event Action<ChatFrame>? MessageReceived;
    public event Action<ChatFrame>? AckReceived;
    public event Action<ChatFrame>? TypingReceived;
    public event Action<IReadOnlyList<string>>? PresenceChanged;

    public bool IsOnline(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return false;

        lock (_sync)
            return _online.Contains(email);
    }

    public int OnlineCount
    {
        get
        {
            lock (_sync)
                return _online.Count;
        }
    }

    public void Start(User user)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return;

        _user = user;
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => RunAsync(user, _cts.Token));
    }

    /// <summary>Применяет новые хост/порт и переподключается (используется настройками чата в профиле).</summary>
    public void Restart(string host, int port)
    {
        var user = _user;
        Stop();

        _settings.Host = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host.Trim();
        _settings.Port = port;
        _user = user;

        if (user is not null)
            Start(user);
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        _writer = null;
        _connected = false;
        try { _tcp?.Close(); } catch { }

        try { _loop?.Wait(1500); } catch { }
        _loop = null;

        _cts?.Dispose();
        _cts = null;

        if (_ownedServer is not null)
        {
            ChatServer.Release(_ownedServer);
            _ownedServer = null;
        }

        Interlocked.Exchange(ref _started, 0);
    }

    private async Task RunAsync(User user, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            // Локальный сервер: первый запущенный экземпляр занимает порт, остальные подключаются к нему.
            if (_settings.IsLocal && _ownedServer is null)
                _ownedServer = ChatServer.EnsureStarted(_settings.Port);

            TcpClient? tcp = null;
            try
            {
                tcp = new TcpClient { NoDelay = true };
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(2.5));
                    await tcp.ConnectAsync(_settings.Host, _settings.Port, timeout.Token);
                }

                var stream = tcp.GetStream();
                using var reader = new StreamReader(stream, new UTF8Encoding(false), false, 8192, leaveOpen: true);
                var writer = new StreamWriter(stream, new UTF8Encoding(false), 8192, leaveOpen: true)
                {
                    AutoFlush = true,
                    NewLine = "\n"
                };

                _tcp = tcp;
                _writer = writer;

                await WriteFrameAsync(writer, new ChatFrame
                {
                    Type = "hello",
                    Email = user.Email,
                    UserId = user.Id,
                    Name = user.DisplayName
                }, ct);

                SetConnected(true);

                while (!ct.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(ct);
                    if (line is null)
                        break;
                    if (line.Length is 0 or > 64_000)
                        continue;

                    ChatFrame? frame;
                    try
                    {
                        frame = JsonSerializer.Deserialize<ChatFrame>(line, ChatProtocol.JsonOptions);
                    }
                    catch (JsonException)
                    {
                        continue;
                    }

                    if (frame is not null)
                        Dispatch(frame);
                }
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested)
                    break;
            }
            catch (SocketException) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                _writer = null;
                _tcp = null;
                try { tcp?.Close(); } catch { }
                SetConnected(false);
            }

            try
            {
                await Task.Delay(1500, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void SetConnected(bool value)
    {
        if (_connected == value)
            return;

        _connected = value;
        if (!value)
        {
            lock (_sync)
                _online.Clear();
        }

        SafeInvoke(StateChanged);
        if (!value)
            SafeInvoke(() => PresenceChanged?.Invoke(Array.Empty<string>()));
    }

    private void Dispatch(ChatFrame frame)
    {
        switch ((frame.Type ?? string.Empty).ToLowerInvariant())
        {
            case "message":
                SafeInvoke(() => MessageReceived?.Invoke(frame));
                break;

            case "ack":
            case "receipt":
                SafeInvoke(() => AckReceived?.Invoke(frame));
                break;

            case "typing":
                SafeInvoke(() => TypingReceived?.Invoke(frame));
                break;

            case "welcome":
            case "presence":
                var online = frame.Online ?? new List<string>();
                lock (_sync)
                    _online = new HashSet<string>(online, StringComparer.OrdinalIgnoreCase);
                SafeInvoke(() => PresenceChanged?.Invoke(online));
                break;
        }
    }

    private static void SafeInvoke(Action? action)
    {
        try
        {
            action?.Invoke();
        }
        catch
        {
            // Ошибка обработчика не должна ронять сетевой цикл.
        }
    }

    private static async Task WriteFrameAsync(StreamWriter writer, ChatFrame frame, CancellationToken ct)
    {
        var json = ChatProtocol.Serialize(frame);
        await writer.WriteLineAsync(json.AsMemory(), ct);
        await writer.FlushAsync(ct);
    }

    /// <summary>Отправляет кадр на сервер. Возвращает false, если соединения сейчас нет.</summary>
    public bool SendFrame(ChatFrame frame)
    {
        var writer = _writer;
        if (!_connected || writer is null)
            return false;

        try
        {
            _writeLock.Wait();
            try
            {
                writer.WriteLine(ChatProtocol.Serialize(frame));
                writer.Flush();
                return true;
            }
            finally
            {
                _writeLock.Release();
            }
        }
        catch
        {
            return false;
        }
    }

    public bool SendChatMessage(Message message, User author, string recipientEmail) =>
        SendFrame(new ChatFrame
        {
            Type = "message",
            Uid = message.Uid,
            RequestId = message.MatchRequestId,
            AuthorId = author.Id,
            AuthorEmail = author.Email,
            AuthorName = author.DisplayName,
            RecipientEmail = recipientEmail,
            Content = message.Content,
            SentAt = message.SentAt
        });

    public void SendTyping(int requestId, User author, string recipientEmail) =>
        SendFrame(new ChatFrame
        {
            Type = "typing",
            RequestId = requestId,
            AuthorId = author.Id,
            AuthorEmail = author.Email,
            AuthorName = author.DisplayName,
            RecipientEmail = recipientEmail
        });

    public void Dispose() => Stop();
}
