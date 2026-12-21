using BunnyApp.Data;
using BunnyApp.Models;
using BunnyApp.Mvvm;
using BunnyApp.Services;

namespace BunnyApp.ViewModels;

public class AuthViewModel : ObservableObject
{
    private readonly Action<User> _onSuccess;
    private bool _isLogin = true;
    private string _email = string.Empty;
    private string _password = string.Empty;
    private string _displayName = string.Empty;
    private string _studyGroup = string.Empty;
    private string _code = string.Empty;
    private string _error = string.Empty;
    private string _info = string.Empty;
    private string _demoCode = string.Empty;
    private bool _codeSent;
    private bool _isBusy;

    public AuthViewModel(Action<User> onSuccess)
    {
        _onSuccess = onSuccess;
        SubmitCommand = new RelayCommand(Submit);
        SendCodeCommand = new AsyncRelayCommand(() => SendCodeAsync());
        ResendCodeCommand = new AsyncRelayCommand(() => SendCodeAsync());
        DemoCommand = new RelayCommand(DemoLogin);
        EditDetailsCommand = new RelayCommand(EditDetails);
        SwitchModeCommand = new RelayCommand(parameter =>
            IsLogin = (parameter as string) != "register");
    }

    public RelayCommand SubmitCommand { get; }
    public AsyncRelayCommand SendCodeCommand { get; }
    public AsyncRelayCommand ResendCodeCommand { get; }
    public RelayCommand DemoCommand { get; }
    public RelayCommand EditDetailsCommand { get; }
    public RelayCommand SwitchModeCommand { get; }

    public bool IsLogin
    {
        get => _isLogin;
        set
        {
            if (!Set(ref _isLogin, value))
                return;

            ResetCodeState();
            Error = string.Empty;
            Info = string.Empty;
            RaiseModeProperties();
        }
    }

    public bool IsRegister => !IsLogin;

    /// <summary>Поля почты и пароля нужны и при входе, и на первом шаге регистрации.</summary>
    public bool ShowCredentialFields => IsLogin || !CodeSent;

    /// <summary>Регистрация, шаг 1 — данные введены, код ещё не запрашивался.</summary>
    public bool IsRegisterStep1 => IsRegister && !CodeSent;

    /// <summary>Регистрация, шаг 2 — код отправлен, нужно ввести его из письма.</summary>
    public bool IsRegisterStep2 => IsRegister && CodeSent;

    public bool CodeSent
    {
        get => _codeSent;
        private set
        {
            if (Set(ref _codeSent, value))
            {
                OnPropertyChanged(nameof(IsRegisterStep1));
                OnPropertyChanged(nameof(IsRegisterStep2));
                OnPropertyChanged(nameof(ShowCredentialFields));
                OnPropertyChanged(nameof(RegisterSummary));
                OnPropertyChanged(nameof(Email));
            }
        }
    }

    public string FormTitle => IsLogin ? "Вход в аккаунт" : "Регистрация";

    public string FormSubtitle => IsLogin
        ? "Введите почту и пароль, чтобы продолжить."
        : CodeSent
            ? "Мы отправили код на вашу почту — введите его, чтобы завершить регистрацию."
            : "Заполните данные и подтвердите почту кодом из письма.";

    public string Email
    {
        get => _email;
        set
        {
            if (Set(ref _email, value))
                InvalidateCodeIfNeeded();
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (Set(ref _password, value))
                InvalidateCodeIfNeeded();
        }
    }

    public string DisplayName
    {
        get => _displayName;
        set
        {
            if (Set(ref _displayName, value))
                InvalidateCodeIfNeeded();
        }
    }

    public string StudyGroup
    {
        get => _studyGroup;
        set
        {
            if (Set(ref _studyGroup, value))
                InvalidateCodeIfNeeded();
        }
    }

    /// <summary>Код из письма: только цифры, не более 6 символов.</summary>
    public string Code
    {
        get => _code;
        set
        {
            var digits = new string((value ?? string.Empty).Where(char.IsDigit).Take(6).ToArray());
            if (Set(ref _code, digits) && Error.Length > 0)
                Error = string.Empty;
        }
    }

    public string Error
    {
        get => _error;
        set
        {
            if (Set(ref _error, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => Error.Length > 0;

    public string Info
    {
        get => _info;
        private set
        {
            if (Set(ref _info, value))
                OnPropertyChanged(nameof(HasInfo));
        }
    }

    public bool HasInfo => Info.Length > 0;

    /// <summary>В демо-режиме (SMTP не настроен) код показывается прямо на экране.</summary>
    public string DemoCode
    {
        get => _demoCode;
        private set
        {
            if (Set(ref _demoCode, value))
                OnPropertyChanged(nameof(HasDemoCode));
        }
    }

    public bool HasDemoCode => DemoCode.Length > 0;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value))
                OnPropertyChanged(nameof(SendCodeText));
        }
    }

    public string SendCodeText => IsBusy ? "Отправляем код…" : "Получить код на почту";

    private void Submit()
    {
        Error = string.Empty;

        if (IsLogin)
        {
            var (user, error) = AuthService.Login(Email, Password);
            if (user is null)
            {
                Error = error ?? "Не удалось войти.";
                return;
            }
            _onSuccess(user);
            return;
        }

        if (!CodeSent)
            return;

        var (created, registerError) = AuthService.Register(Email, DisplayName, StudyGroup, Password, Code);
        if (created is null)
        {
            Error = registerError ?? "Не удалось создать аккаунт.";
            return;
        }
        _onSuccess(created);
    }

    private async Task SendCodeAsync()
    {
        Error = string.Empty;
        Info = string.Empty;
        DemoCode = string.Empty;
        IsBusy = true;

        try
        {
            var result = await AuthService.SendRegisterCodeAsync(Email, DisplayName, StudyGroup, Password);
            if (!result.Ok)
            {
                Error = result.Error ?? "Не удалось отправить код.";
                return;
            }

            Code = string.Empty;
            CodeSent = true;
            DemoCode = result.DemoCode ?? string.Empty;
            Info = result.DemoMode
                ? "Почтовый сервер не настроен (демо-режим): письмо сохранено в локальную папку outbox, а код показан ниже."
                : $"Код отправлен на {Email.Trim().ToLowerInvariant()}. Проверьте почту — письмо приходит в течение минуты.";

            RaiseModeProperties();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Краткая сводка введённых данных на шаге ввода кода.</summary>
    public string RegisterSummary
    {
        get
        {
            var name = DisplayName.Trim();
            var group = StudyGroup.Trim();
            return group.Length > 0 ? $"{name} · {group}" : name;
        }
    }

    private void EditDetails()
    {
        ResetCodeState();
        Error = string.Empty;
        RaiseModeProperties();
    }

    private void DemoLogin()
    {
        var (user, error) = AuthService.Login(SeedData.DemoEmail, SeedData.DemoPassword);
        if (user is null)
        {
            Error = error ?? "Демо-аккаунт недоступен.";
            return;
        }
        _onSuccess(user);
    }

    /// <summary>Если после получения кода пользователь изменил данные — код нужно запросить заново.</summary>
    private void InvalidateCodeIfNeeded()
    {
        if (!_codeSent)
            return;

        ResetCodeState();
        Info = string.Empty;
        DemoCode = string.Empty;
        Error = string.Empty;
        Code = string.Empty;
        RaiseModeProperties();
    }

    private void ResetCodeState()
    {
        CodeSent = false;
        DemoCode = string.Empty;
        Code = string.Empty;
        Info = string.Empty;
    }

    private void RaiseModeProperties()
    {
        OnPropertyChanged(nameof(IsRegister));
        OnPropertyChanged(nameof(IsRegisterStep1));
        OnPropertyChanged(nameof(IsRegisterStep2));
        OnPropertyChanged(nameof(ShowCredentialFields));
        OnPropertyChanged(nameof(FormTitle));
        OnPropertyChanged(nameof(FormSubtitle));
    }
}
