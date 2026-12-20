# Алгоритм подбора учебных напарников (`BunnyMatchEngine`)

В АИС **«Bunny»** используется трёхэтапный гибридный алгоритм рекомендации напарников, реализованный в модуле `Bunny.Core`. В отличие от простого подсчёта совпадений по тегам, движок анализирует векторы компетенций и рассчитывает **двустороннюю гармоническую совместимость** (`BunnyScore`), чтобы пара подходила обоим участникам одинаково хорошо.

---

## Архитектура конвейера подбора (Pipeline)

```text
[Все профили в БД]
       │
       ▼
┌─────────────────────────────────────────────────────────────┐
│ Этап 1. Жёсткая фильтрация (Hard Constraints)               │
│ • Исключение самого себя и уже обработанных заявок          │
│ • Наличие минимум 1 общей дисциплины                        │
│ • Пересечение свободного времени ≥ 45 минут в неделю        │
└──────────────────────────────┬──────────────────────────────┘
                               │ отфильтрованные кандидаты
                               ▼
┌─────────────────────────────────────────────────────────────┐
│ Этап 2. Векторизация и косинусное сходство (Cosine Sim)     │
│ • Построение векторов компетенций и целей обучения          │
│ • Расчёт угла между векторами пользователей A и B           │
└──────────────────────────────┬──────────────────────────────┘
                               │ Sim_vec ∈ [0; 1]
                               ▼
┌─────────────────────────────────────────────────────────────┐
│ Этап 3. Двусторонний скоринг и гармоническое среднее        │
│ • Оценка плотности расписания (R_time) и уровней (R_level)  │
│ • Расчёт направленных оценок P(A → B) и P(B → A)            │
│ • Вычисление BunnyScore и отсечение кандидатов < 40%        │
└──────────────────────────────┬──────────────────────────────┘
                               │
                               ▼
            [Отсортированная лента рекомендаций]
```

---

## Этап 1. Жёсткая фильтрация (Hard Constraints)

На первом шаге на уровне SQL-запроса (EF Core) из выборки исключаются кандидаты $B$, не подходящие текущему пользователю $A$ по базовым критериям:

1. **Исключение дублей и отказов:** $B \neq A$, и в таблице `MatchRequests` между $A$ и $B$ отсутствует запись со статусом `Pending`, `Accepted` или `Declined`.
2. **Общий предметный интерес:** пересечение множеств выбранных дисциплин не пусто ($S_A \cap S_B \neq \emptyset$).
3. **Совместимость графика (`Availability`):** суммарное пересечение свободных временных слотов по дням недели составляет не менее **45 минут в неделю**:

$$T_{overlap}(A, B) = \sum_{d \in Days} \max\left(0, \min(End_{A,d}, End_{B,d}) - \max(Start_{A,d}, Start_{B,d})\right) \ge 45\text{ мин}$$

---

## Этап 2. Векторное сходство компетенций и целей

Для каждого пользователя формируется числовой вектор признаков $\vec{V}$ размерности $N + M$, где $N$ — количество предметов в справочнике `Subjects`, а $M$ — количество возможных целей обучения `UserGoals`:

* Координаты предметов принимают значения уровня владения (`SkillLevel`):
  * `0` — предмет не изучается;
  * `1` — `Beginner` (Начальный);
  * `2` — `Intermediate` (Средний);
  * `3` — `Advanced` (Продвинутый).
* Координаты целей обучения принимают бинарные значения (`1` — цель выбрана, `0` — не выбрана).

Сходство учебных интересов между пользователями $A$ и $B$ вычисляется как **косинусное сходство**:

$$Sim_{vec}(A, B) = \frac{\vec{V}_A \cdot \vec{V}_B}{\|\vec{V}_A\| \times \|\vec{V}_B\|} = \frac{\sum_{i=1}^{N+M} V_{A,i} \cdot V_{B,i}}{\sqrt{\sum_{i=1}^{N+M} V_{A,i}^2} \times \sqrt{\sum_{i=1}^{N+M} V_{B,i}^2}} \in [0; 1]$$

---

## Этап 3. Двусторонняя оценка и расчёт `BunnyScore`

Алгоритм учитывает, что кандидат $B$ может подходить пользователю $A$, но сам $B$ ищет напарника с другими параметрами. Поэтому вычисляются две направленные оценки привлекательности: $P(A \to B)$ и $P(B \to A)$.

### 3.1. Компоненты направленной оценки
* **$R_{time}(A \to B) \in [0; 1]$ — коэффициент плотности расписания:**

$$R_{time}(A \to B) = \min\left(1.0, \frac{T_{overlap}(A, B)}{T_{total}(A)}\right)$$

где $T_{total}(A)$ — суммарное свободное время пользователя $A$ в неделю.

* **$R_{level}(A \to B) \in [0; 1]$ — совместимость уровней по общим предметам:**
  Зависит от выбранного пользователем $A$ режима обучения (`PreferredMode`):
  * **Режим `PeerToPeer` (равный уровень):**
    * Разница уровней $\Delta = 0 \implies 1.0$
    * Разница уровней $\Delta = 1 \implies 0.6$
    * Разница уровней $\Delta = 2 \implies 0.2$
  * **Режим `MentorMentee` (обмен опытом / наставничество):**
    * Разница уровней $\Delta = 1 \implies 1.0$
    * Разница уровней $\Delta = 2 \implies 0.7$
    * Разница уровней $\Delta = 0 \implies 0.5$

### 3.2. Формула итогового рейтинга
Направленная оценка складывается из взвешенной суммы метрик:

$$P(A \to B) = 0.50 \cdot Sim_{vec}(A, B) + 0.30 \cdot R_{time}(A \to B) + 0.20 \cdot R_{level}(A \to B)$$

Итоговый индекс совместимости **`BunnyScore`** рассчитывается как **среднее гармоническое** двух направленных оценок:

$$BunnyScore(A, B) = \frac{2 \cdot P(A \to B) \cdot P(B \to A)}{P(A \to B) + P(B \to A)} \times 100\%$$

> **Почему среднее гармоническое?** Если $P(A \to B) = 0.90$, а $P(B \to A) = 0.20$, среднее арифметическое дало бы $55\%$, но среднее гармоническое снизит оценку до $32.7\%$ и отсечёт асимметричную пару.

Кандидаты с результатом **$BunnyScore \ge 40\%$** передаются в `MatchFeedViewModel` и сортируются по убыванию.

---

## Пример реализации на C# (`src/Bunny.Core/Services/BunnyMatchEngine.cs`)

```csharp
namespace Bunny.Core.Services;

public sealed class BunnyMatchEngine
{
    private const double MinThresholdPercent = 40.0;
    private const int MinOverlapMinutes = 45;

    public double CalculateBunnyScore(
        UserVector userA,
        UserVector userB,
        int overlapMinutes)
    {
        if (overlapMinutes < MinOverlapMinutes)
            return 0.0;

        double simVec = ComputeCosineSimilarity(userA.Features, userB.Features);
        if (simVec <= 0.0)
            return 0.0;

        double pAtoB = ComputeDirectedScore(userA, userB, simVec, overlapMinutes);
        double pBtoA = ComputeDirectedScore(userB, userA, simVec, overlapMinutes);

        if (pAtoB + pBtoA == 0.0)
            return 0.0;

        double harmonicMean = (2.0 * pAtoB * pBtoA) / (pAtoB + pBtoA);
        double scorePercent = Math.Round(harmonicMean * 100.0, 1);

        return scorePercent >= MinThresholdPercent ? scorePercent : 0.0;
    }

    private static double ComputeDirectedScore(
        UserVector source,
        UserVector target,
        double simVec,
        int overlapMinutes)
    {
        double rTime = source.TotalAvailableMinutes > 0
            ? Math.Min(1.0, (double)overlapMinutes / source.TotalAvailableMinutes)
            : 0.0;

        double rLevel = ComputeLevelCompatibility(source, target);

        return (0.50 * simVec) + (0.30 * rTime) + (0.20 * rLevel);
    }

    private static double ComputeCosineSimilarity(double[] vecA, double[] vecB)
    {
        double dot = 0.0, normA = 0.0, normB = 0.0;
        for (int i = 0; i < vecA.Length; i++)
        {
            dot += vecA[i] * vecB[i];
            normA += vecA[i] * vecA[i];
            normB += vecB[i] * vecB[i];
        }

        return (normA == 0.0 || normB == 0.0)
            ? 0.0
            : dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }

    private static double ComputeLevelCompatibility(UserVector source, UserVector target)
    {
        var sharedSubjects = source.SubjectLevels.Keys
            .Intersect(target.SubjectLevels.Keys)
            .ToList();

        if (sharedSubjects.Count == 0)
            return 0.0;

        double sum = 0.0;
        foreach (int subjectId in sharedSubjects)
        {
            int diff = Math.Abs(source.SubjectLevels[subjectId] - target.SubjectLevels[subjectId]);
            sum += source.PreferredMode == LearningMode.PeerToPeer
                ? diff switch { 0 => 1.0, 1 => 0.6, _ => 0.2 }
                : diff switch { 1 => 1.0, 2 => 0.7, _ => 0.5 };
        }

        return sum / sharedSubjects.Count;
    }
}
```
