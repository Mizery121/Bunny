# Архитектура ПО «Bunny»

Система **Bunny** разработана как настольное приложение для Windows на платформе **.NET 10** с применением паттерна проектирования **MVVM (Model-View-ViewModel)** и слоистой архитектуры (Layered Architecture).

Документ описывает фактическую реализацию: WPF, SQLite, прямые ADO.NET-запросы и собственный TCP-обмен.

---

## 1. Схема взаимодействия компонентов

```text
+-------------------------------------------------------------------+
|                   Слой представления (Views, XAML)                |
|   [AuthView] [ShellView] [DashboardView] [MatchesView] ...        |
+---------------------------------+---------------------------------+
                                  | DataBinding / Commands
                                  v
+-------------------------------------------------------------------+
|              Слой модели представления (ViewModels)               |
|  ObservableObject, RelayCommand, AsyncRelayCommand                |
|  AuthViewModel · ShellViewModel · DashboardViewModel · ...        |
+---------------------------------+---------------------------------+
                                  | вызовы сервисов
                                  v
+-------------------------------------------------------------------+
|                    Слой бизнес-логики (Services)                  |
|  AuthService · EmailService · MatchEngine/MatchService            |
|  RequestService · ChatService · NotificationService               |
|  MeetingService · PasswordHasher · AppSession                     |
|  TcpChat (ChatServer / ChatClient / ChatProtocol)                 |
+---------------------------------+---------------------------------+
                                  | ADO.NET (SqliteCommand)
                                  v
+-------------------------------------------------------------------+
|                    Слой доступа к данным (Data)                   |
|      BunnyDb (схема, миграции, AppPaths) · BunnyRepository        |
|                     SeedData (демонстрационные данные)            |
+---------------------------------+---------------------------------+
                                  | файл БД
                                  v
+-------------------------------------------------------------------+
|              SQLite: %LocalAppData%\BunnyStudy\bunny.db           |
|  [Users] [Subjects] [UserSubjects] [UserGoals] [CustomGoals]      |
|  [Availabilities] [MatchRequests] [Messages] [Meetings]           |
|  [EmailCodes] [NotificationReads]                                 |
+-------------------------------------------------------------------+
```

---

## 2. Состав решения (Solution Structure)

Решение состоит из одного проекта WPF — это осознанное упрощение учебного проекта: слои разделены папками и пространствами имён, а не отдельными сборками.

| Папка | Назначение | Ключевые типы |
| :--- | :--- | :--- |
| `Views/` | XAML-экраны, только разметка и привязки | `AuthView`, `ShellView`, `DashboardView`, `MatchesView`, `RequestsView`, `ChatView`, `NotificationsView`, `ScheduleView`, `ProfileView` |
| `ViewModels/` | Состояние экрана, команды, вычисляемые свойства | `AuthViewModel`, `ShellViewModel`, `DashboardViewModel`, `MatchesViewModel`, `RequestsViewModel`, `ChatViewModel`, `NotificationsViewModel`, `ScheduleViewModel`, `ProfileViewModel` |
| `Services/` | Сценарии предметной области | `AuthService`, `EmailService`, `MatchEngine`, `MatchService`, `RequestService`, `ChatService`, `NotificationService`, `MeetingService`, `PasswordHasher`, `AppSession`, `TcpChat` |
| `Data/` | Схема SQLite, миграции, ADO.NET-запросы, демо-данные | `BunnyDb`, `BunnyRepository`, `SeedData`, `AppPaths` |
| `Models/` | Доменные сущности и справочники | `User`, `Subject`, `UserSubject`, `UserGoal`, `CustomGoal`, `Availability`, `MatchRequest`, `Message`, `Meeting`, `Labels` |
| `Mvvm/` | База MVVM | `ObservableObject`, `RelayCommand`, `AsyncRelayCommand` |
| `Styles/` | Единая тема | `Theme.xaml`: палитра, карточки, кнопки, поля, чипы, навигация |
| `Assets/` | Ресурсы | `bunny.ico`, `bunny.png` |

### 2.1. Навигация

`MainWindow` содержит `ContentControl`, привязанный к `ShellViewModel.Current`. Соответствие «модель представления → представление» задано через `DataTemplate` в `App.xaml`, поэтому WPF сам подставляет нужный экран по типу. Переход выполняется командой `ShellViewModel.Navigate`, боковая панель подсвечивает активный раздел.

---

## 3. Назначение слоёв

### 3.1. Слой представления (Views)

Содержит только разметку, стили и привязки; бизнес-логики нет:

* `AuthView` — вход и регистрация с подтверждением почты кодом.
* `ShellView` — каркас: боковая навигация, шапка, область содержимого.
* `DashboardView` — сводка, ближайшие занятия, прогресс по предметам, график активности, история встреч.
* `MatchesView` — карточки кандидатов с BunnyScore, общими предметами и пересечением времени.
* `RequestsView` — входящие и исходящие заявки.
* `ChatView` — список диалогов, история сообщений, поле ввода, статус доставки.
* `NotificationsView` — лента уведомлений с фильтрами.
* `ScheduleView` — свободные слоты: повторяющиеся по дням недели и разовые с датой.
* `ProfileView` — профиль: имя, группа, описание, формат подготовки, предметы с уровнем, цели.

### 3.2. Слой модели представления (ViewModels)

* Хранит состояние экрана и вычисляемые свойства, реализует `INotifyPropertyChanged` через базовый `ObservableObject`.
* Команды: `RelayCommand` для синхронных действий и `AsyncRelayCommand` для операций с БД и сетью.
* Зависимости передаются через конструктор: `ShellViewModel` создаёт модели представления разделов и владеет общими сервисами (`ChatClient`, текущий пользователь).
* Долгие операции (отправка кода, соединение с сервером) выполняются асинхронно, интерфейс не блокируется.

### 3.3. Слой бизнес-логики (Services)

* **`AuthService`** — регистрация и вход, проверка кодов подтверждения, политика пароля.
* **`EmailService`** — отправка кода по SMTP либо демо-режим с сохранением письма в `outbox`.
* **`MatchEngine`** — алгоритм BunnyScore: жёсткие фильтры и гармоническое среднее направленных оценок.
* **`MatchService`** — выборка кандидатов и сопоставление с существующими заявками.
* **`RequestService`** — создание заявок, смена статуса `Pending` → `Accepted` / `Declined`.
* **`ChatService`** — сообщения и диалоги по принятым парам.
* **`TcpChat`** — `ChatServer` (встроенный сервер), `ChatClient` (клиент с автопереподключением), `ChatProtocol` (JSON-кадры).
* **`NotificationService`** — вычисление ленты уведомлений из текущего состояния данных.
* **`MeetingService`** — история проведённых занятий, оценки и репутация напарника.
* **`PasswordHasher`** — хеширование пароля (SHA-256 с «перцем», учебная схема).
* **`AppSession`** — текущий пользователь.

### 3.4. Слой доступа к данным (Data)

* **`BunnyDb`** — открывает соединение, выполняет DDL (`CREATE TABLE IF NOT EXISTS`), создаёт индексы и точечные миграции (`ALTER TABLE ADD COLUMN`, если колонки нет). Путь к файлу задаёт `AppPaths.DataDirectory`.
* **`BunnyRepository`** — параметризованные запросы ADO.NET: пользователи, предметы, цели, слоты, заявки, сообщения, встречи, коды, отметки уведомлений. Связанные объекты собираются из нескольких запросов и связываются в памяти.
* **`SeedData`** — демонстрационные данные при пустой базе.

ORM не используется: это требование учебного задания, все запросы — через `SqliteCommand` с параметрами.

---

## 4. Модель данных (основные сущности)

| Сущность | Назначение | Ключевые поля |
| :--- | :--- | :--- |
| **`Users`** | Учётная запись | `Id`, `Email` (уникальный), `PasswordHash`, `PreferredMode`, `AvatarColor` |
| **`Subjects`** | Справочник предметов | `Id`, `Title`, `Category` |
| **`UserSubjects`** | Предметы пользователя и уровень | `UserId`, `SubjectId`, `Level` (1–3) |
| **`UserGoals`** | Стандартные цели | `UserId`, `Goal` |
| **`CustomGoals`** | Свои цели | `UserId`, `Title` |
| **`Availabilities`** | Свободные слоты | `UserId`, `DayOfWeek`, `StartMinutes`, `EndMinutes`, `Date` |
| **`MatchRequests`** | Заявки на пару | `SenderId`, `ReceiverId`, `Status`, `CreatedAt` |
| **`Messages`** | Сообщения диалога | `MatchRequestId`, `AuthorId`, `Uid`, `Content`, `Delivered` |
| **`Meetings`** | Проведённые занятия | `RequestId`, `AuthorId`, `PartnerId`, `Minutes`, `Rating`, `Note` |
| **`EmailCodes`** | Коды подтверждения почты | `Email`, `Code`, `ExpiresAt`, `IsUsed` |
| **`NotificationReads`** | Прочитанные уведомления | `UserId`, `NotificationKey` |

Связи: пользователь → предметы / цели / слоты (1:N), заявка → сообщения (1:N), заявка → встречи (1:N). Профильные записи удаляются каскадно; заявки защищены ограничением `ON DELETE RESTRICT`.

---

## 5. Поток данных (на примере подбора напарников)

1. Пользователь открывает раздел «Подбор» → `ShellViewModel.Navigate` создаёт и активирует `MatchesViewModel`.
2. `MatchesViewModel` вызывает `MatchService.GetCandidates(userId)`.
3. `MatchService` читает пользователя и остальных через `BunnyRepository`, затем для каждой пары вызывает `MatchEngine.Evaluate`.
4. `MatchEngine` отбрасывает неподходящих (нет общего предмета, пересечение < 45 минут, низкое сходство) и считает `BunnyScore` как гармоническое среднее направленных оценок.
5. `MatchesViewModel` складывает результат в `ObservableCollection<MatchCandidateVm>`; WPF автоматически строит карточки в `MatchesView`.
6. Отправка заявки вызывает `RequestService`, обновляет статус карточки и счётчик в навигации.

### 5.1. Поток сообщения в чате

```text
ChatViewModel.Send
   → ChatService.SaveMessage (SQLite, Uid)
   → ChatClient.Send (кадр message по TCP)
        → ChatServer: доставка адресату / очередь до 200 кадров
        ← кадр ack  → MessageVm.Delivered = true
```

Если получатель не в сети, сообщение остаётся в очереди сервера и доставляется при подключении; история при этом уже сохранена локально.

---

## 6. Развёртывание

| Компонент | Требование |
| :--- | :--- |
| ОС | Windows 10/11 x64 |
| Среда выполнения | Не требуется: дистрибутив self-contained |
| Данные | `%LocalAppData%\BunnyStudy\` (создаётся автоматически) |
| Сеть | Локальный TCP-порт 5055 для чата (переопределяется `chat.json`) |

Поставка — один файл `Bunny.exe` (публикация `PublishSingleFile` + `EnableCompressionInSingleFile`). Обновление сводится к замене файла; данные в профиле пользователя сохраняются.
