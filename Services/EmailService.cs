using System.IO;
using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using BunnyApp.Data;

namespace BunnyApp.Services;

public sealed record EmailSendResult(bool Ok, bool DemoMode, string? Error);

/// <summary>
/// Отправка письма с кодом подтверждения почты.
///
/// Два режима работы:
/// 1) Реальная отправка по SMTP — если заполнен файл %LocalAppData%\BunnyStudy\smtp.json
///    (или переменные окружения BUNNY_SMTP_HOST / _PORT / _USER / _PASSWORD / _FROM).
///    Подходит любой ящик с доступом по SMTP, например Яндекс Почта или Gmail
///    (для них нужен пароль приложения, а не обычный пароль от аккаунта).
/// 2) Демо-режим (по умолчанию, если SMTP не настроен) — письмо не уходит в интернет,
///    а сохраняется в %LocalAppData%\BunnyStudy\outbox\*.txt; код при этом показывается
///    прямо в окне приложения, чтобы регистрацию можно было проверить без почтового сервера.
/// </summary>
public static class EmailService
{
    private sealed class SmtpSettings
    {
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; } = 587;
        public bool UseSsl { get; set; } = true;
        public string User { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string From { get; set; } = string.Empty;
        public string FromName { get; set; } = "Bunny";
    }

    public static string SettingsPath => Path.Combine(AppPaths.DataDirectory, "smtp.json");
    public static string OutboxDirectory => Path.Combine(AppPaths.DataDirectory, "outbox");

    public static bool IsConfigured => LoadSettings() is not null;

    private static SmtpSettings? LoadSettings()
    {
        SmtpSettings? settings = null;

        if (File.Exists(SettingsPath))
        {
            try
            {
                settings = JsonSerializer.Deserialize<SmtpSettings>(
                    File.ReadAllText(SettingsPath),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch
            {
                settings = null;
            }
        }

        settings ??= new SmtpSettings();

        // Переменные окружения имеют приоритет над файлом настроек.
        var host = Environment.GetEnvironmentVariable("BUNNY_SMTP_HOST");
        var user = Environment.GetEnvironmentVariable("BUNNY_SMTP_USER");
        var password = Environment.GetEnvironmentVariable("BUNNY_SMTP_PASSWORD");
        var from = Environment.GetEnvironmentVariable("BUNNY_SMTP_FROM");
        var port = Environment.GetEnvironmentVariable("BUNNY_SMTP_PORT");
        var ssl = Environment.GetEnvironmentVariable("BUNNY_SMTP_SSL");

        if (!string.IsNullOrWhiteSpace(host)) settings.Host = host;
        if (!string.IsNullOrWhiteSpace(user)) settings.User = user;
        if (!string.IsNullOrWhiteSpace(password)) settings.Password = password;
        if (!string.IsNullOrWhiteSpace(from)) settings.From = from;
        if (int.TryParse(port, out var parsedPort)) settings.Port = parsedPort;
        if (bool.TryParse(ssl, out var parsedSsl)) settings.UseSsl = parsedSsl;

        if (string.IsNullOrWhiteSpace(settings.Host) || string.IsNullOrWhiteSpace(settings.User))
            return null;

        return settings;
    }

    public static async Task<EmailSendResult> SendCodeAsync(string toEmail, string code)
    {
        const string subject = "Bunny — код подтверждения почты";
        var body =
            "Здравствуйте!\n\n" +
            $"Ваш код подтверждения для регистрации в Bunny: {code}\n" +
            "Код действует 10 минут. Никому его не сообщайте.\n\n" +
            "Если вы не регистрировались в Bunny, просто проигнорируйте это письмо.";

        var settings = LoadSettings();

        // Демо-режим: SMTP не настроен — складываем письмо в локальный outbox.
        if (settings is null)
        {
            try
            {
                Directory.CreateDirectory(OutboxDirectory);
                var safeEmail = string.Concat(toEmail.Select(ch =>
                    char.IsLetterOrDigit(ch) || ch is '@' or '.' or '-' or '_' ? ch : '_'));
                var fileName = $"{DateTime.Now:yyyyMMdd_HHmmss}_{safeEmail}.txt";
                var content = $"Кому: {toEmail}\nТема: {subject}\n\n{body}";
                await File.WriteAllTextAsync(Path.Combine(OutboxDirectory, fileName), content, Encoding.UTF8);
                return new EmailSendResult(true, true, null);
            }
            catch (Exception ex)
            {
                return new EmailSendResult(false, true, "Не удалось сохранить письмо в outbox: " + ex.Message);
            }
        }

        // Реальная отправка через SMTP-сервер.
        try
        {
            using var message = new MailMessage
            {
                From = new MailAddress(
                    string.IsNullOrWhiteSpace(settings.From) ? settings.User : settings.From,
                    settings.FromName),
                Subject = subject,
                Body = body,
                IsBodyHtml = false
            };
            message.To.Add(toEmail);

            using var client = new SmtpClient(settings.Host, settings.Port)
            {
                EnableSsl = settings.UseSsl,
                Credentials = new NetworkCredential(settings.User, settings.Password)
            };

            await client.SendMailAsync(message);
            return new EmailSendResult(true, false, null);
        }
        catch (Exception ex)
        {
            return new EmailSendResult(false, false,
                "Не удалось отправить письмо через SMTP: " + ex.Message +
                ". Проверьте настройки в smtp.json (хост, порт, логин и пароль приложения).");
        }
    }
}
