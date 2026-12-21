using System.Net.Mail;
using BunnyApp.Data;
using BunnyApp.Models;

namespace BunnyApp.Services;

/// <summary>Результат отправки кода подтверждения регистрации.</summary>
public sealed record SendCodeResult(bool Ok, bool DemoMode, string? DemoCode, string? Error);

public static class AuthService
{
    public const int CodeLifetimeMinutes = 10;

    private static readonly string[] Palette =
    {
        "#5B6CFF", "#F0719A", "#38BDF8", "#A78BFA", "#34D399",
        "#FBBF24", "#F97316", "#22D3EE", "#8B5CF6", "#FB7185"
    };

    public static (User? User, string? Error) Login(string email, string password)
    {
        var normalized = email.Trim().ToLowerInvariant();
        if (normalized.Length == 0 || password.Length == 0)
            return (null, "Введите почту и пароль.");

        var user = BunnyRepository.GetUserByEmail(normalized);
        if (user is null)
            return (null, "Пользователь с такой почтой не найден.");
        if (!PasswordHasher.Verify(normalized, password, user.PasswordHash))
            return (null, "Неверный пароль. Попробуйте ещё раз.");

        return (user, null);
    }

    /// <summary>
    /// Шаг 1 регистрации: проверяет введённые данные, генерирует 6-значный код,
    /// сохраняет его в БД (срок действия 10 минут) и отправляет письмо.
    /// Без настроенного SMTP работает демо-режим: письмо пишется в outbox,
    /// а код возвращается в DemoCode и показывается пользователю в окне.
    /// </summary>
    public static async Task<SendCodeResult> SendRegisterCodeAsync(
        string email, string displayName, string studyGroup, string password)
    {
        var (normalized, _, _, validationError) = ValidateRegistration(email, displayName, studyGroup, password);
        if (validationError is not null)
            return new SendCodeResult(false, false, null, validationError);

        var code = Random.Shared.Next(100000, 1000000).ToString();

        try
        {
            BunnyRepository.InsertEmailCode(normalized, code, DateTime.UtcNow.AddMinutes(CodeLifetimeMinutes));
        }
        catch (Exception ex)
        {
            return new SendCodeResult(false, false, null, "Не удалось сохранить код подтверждения: " + ex.Message);
        }

        var sent = await EmailService.SendCodeAsync(normalized, code);
        if (!sent.Ok)
            return new SendCodeResult(false, sent.DemoMode, null, sent.Error ?? "Не удалось отправить код.");

        return new SendCodeResult(true, sent.DemoMode, sent.DemoMode ? code : null, null);
    }

    /// <summary>
    /// Шаг 2 регистрации: проверяет код из письма и только после этого создаёт аккаунт.
    /// Код одноразовый; повторная отправка делает предыдущий код недействительным.
    /// </summary>
    public static (User? User, string? Error) Register(
        string email, string displayName, string studyGroup, string password, string code)
    {
        var (normalized, name, group, validationError) = ValidateRegistration(email, displayName, studyGroup, password);
        if (validationError is not null)
            return (null, validationError);

        var entered = (code ?? string.Empty).Trim();
        if (entered.Length == 0)
            return (null, "Введите код подтверждения из письма.");

        var saved = BunnyRepository.GetLatestEmailCode(normalized);
        if (saved is null)
            return (null, "Код для этой почты не запрашивался. Нажмите «Получить код».");
        if (saved.ExpiresAt < DateTime.UtcNow)
            return (null, "Срок действия кода истёк. Отправьте код ещё раз.");
        if (!string.Equals(saved.Code, entered, StringComparison.Ordinal))
            return (null, "Неверный код подтверждения. Проверьте цифры из письма.");

        var user = new User
        {
            Email = normalized,
            PasswordHash = PasswordHasher.Hash(normalized, password),
            DisplayName = name,
            StudyGroup = group,
            Bio = "Расскажите о себе и цели подготовки — так проще найти напарника.",
            PreferredMode = LearningMode.PeerToPeer,
            AvatarColor = Palette[Random.Shared.Next(Palette.Length)]
        };

        try
        {
            BunnyRepository.InsertUser(user);
            BunnyRepository.MarkEmailCodeUsed(saved.Id);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            return (null, "Аккаунт с такой почтой уже существует.");
        }

        return (BunnyRepository.GetUserById(user.Id), null);
    }

    public static User? GetById(int id) => BunnyRepository.GetUserById(id);

    private static (string Email, string DisplayName, string StudyGroup, string? Error) ValidateRegistration(
        string email, string displayName, string studyGroup, string password)
    {
        var normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
        var name = (displayName ?? string.Empty).Trim();
        var group = (studyGroup ?? string.Empty).Trim();

        if (name.Length < 2)
            return (normalized, name, group, "Укажите имя (минимум 2 символа).");
        if (!IsValidEmail(normalized))
            return (normalized, name, group, "Похоже, почта указана неверно. Пример: student@example.com.");
        if ((password ?? string.Empty).Length < 6)
            return (normalized, name, group, "Пароль должен содержать минимум 6 символов.");
        if (BunnyRepository.EmailExists(normalized))
            return (normalized, name, group, "Аккаунт с такой почтой уже существует.");

        return (normalized, name, group, null);
    }

    public static bool IsValidEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            return false;

        var at = email.LastIndexOf('@');
        var domain = email[(at + 1)..];
        if (domain.Length < 3 || !domain.Contains('.'))
            return false;

        return MailAddress.TryCreate(email, out var parsed) && parsed.Address == email;
    }
}
