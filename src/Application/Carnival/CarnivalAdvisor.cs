using System.Text;
using System.Text.Json;
using DraftAssistant.Application.Abstractions;

namespace DraftAssistant.Application.Carnival;

/// <summary>
/// «Балаган безумия» (PvE-режим Dark Carnival): совет по снимку экрана через ИИ.
/// Статистики по этому режиму в открытых API нет, поэтому советы даёт модель по тому, что видно
/// на экране (описания сувениров, магазин, шестерёнки), гайду из data/carnival/guide.md и памяти забега.
/// Программа только смотрит на экран и показывает текст — в игру ничего не отправляется.
/// </summary>
public sealed class CarnivalAdvisor(ICarnivalModel model, Func<string> guide, IAppLog log)
{
    /// <summary>После такого перерыва забег считается новым и память очищается.</summary>
    public static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(45);

    private readonly object _gate = new();
    private readonly List<string> _memory = [];
    private DateTimeOffset _lastRequest = DateTimeOffset.MinValue;

    public event Action? MemoryChanged;

    /// <summary>Что модель запомнила о текущем забеге (герой, взятые сувениры, состав команды).</summary>
    public IReadOnlyList<string> Memory { get { lock (_gate) return _memory.ToList(); } }

    public void ResetRun()
    {
        lock (_gate) _memory.Clear();
        MemoryChanged?.Invoke();
    }

    public void AddNote(string note)
    {
        if (string.IsNullOrWhiteSpace(note)) return;
        lock (_gate) Remember([note.Trim()]);
        MemoryChanged?.Invoke();
    }

    /// <summary>Совет по снимку экрана (горячая клавиша).</summary>
    public async Task<CarnivalAdvice> AdviseAsync(byte[] screenshotJpeg, CancellationToken ct)
    {
        string memory = PrepareMemory();
        var text = new StringBuilder();
        text.AppendLine("Снимок экрана Dota 2 в режиме «Балаган безумия». Что мне сейчас делать?");
        text.AppendLine();
        text.AppendLine(memory);

        string raw = await model.AskJsonAsync(SystemPrompt(), text.ToString(), screenshotJpeg, AdviceSchema, ct).ConfigureAwait(false);
        var advice = CarnivalAdvice.Parse(raw);
        lock (_gate) Remember(advice.Remember);
        MemoryChanged?.Invoke();
        log.Info($"Балаган: {advice.Screen} → {advice.Headline}");
        return advice;
    }

    /// <summary>Вопрос текстом (раздел «Балаган»), по желанию со снимком экрана и поиском в интернете.</summary>
    public async Task<string> AskAsync(string question, byte[]? screenshotJpeg, bool webSearch, CancellationToken ct)
    {
        string memory = PrepareMemory();
        string text = $"{question.Trim()}\n\n{memory}";
        string answer = await model.AskTextAsync(SystemPrompt(QuestionFormat), text, screenshotJpeg, webSearch, ct).ConfigureAwait(false);
        log.Info($"Балаган, вопрос: {question.Trim()}");
        return answer.Trim();
    }

    private string PrepareMemory()
    {
        bool reset;
        List<string> notes;
        lock (_gate)
        {
            reset = _memory.Count > 0 && DateTimeOffset.Now - _lastRequest > RunTimeout;
            if (reset) _memory.Clear();
            _lastRequest = DateTimeOffset.Now;
            notes = _memory.ToList();
        }
        if (reset) MemoryChanged?.Invoke();
        return notes.Count == 0
            ? "Память забега: пока пусто (новый забег или я ещё ничего не спрашивал)."
            : "Память забега (что уже известно из прошлых снимков и моих заметок):\n" + string.Join("\n", notes.Select(n => "- " + n));
    }

    /// <summary>Новые факты заменяют старые с тем же началом («Герой: …»), всего не больше 30.</summary>
    private void Remember(IEnumerable<string> notes)
    {
        foreach (var raw in notes)
        {
            var note = raw.Trim();
            if (note.Length == 0) continue;
            int colon = note.IndexOf(':');
            if (colon > 0 && colon < 30)
            {
                var key = note[..(colon + 1)];
                bool single = key.StartsWith("Герой", StringComparison.OrdinalIgnoreCase) ||
                              key.StartsWith("Сложность", StringComparison.OrdinalIgnoreCase) ||
                              key.StartsWith("Этаж", StringComparison.OrdinalIgnoreCase) ||
                              key.StartsWith("Команда", StringComparison.OrdinalIgnoreCase) ||
                              key.StartsWith("Золото", StringComparison.OrdinalIgnoreCase);
                if (single) _memory.RemoveAll(m => m.StartsWith(key, StringComparison.OrdinalIgnoreCase));
            }
            if (_memory.Contains(note, StringComparer.OrdinalIgnoreCase)) continue;
            _memory.Add(note);
        }
        if (_memory.Count > 30) _memory.RemoveRange(0, _memory.Count - 30);
    }

    private string SystemPrompt(string? format = null)
    {
        var g = guide();
        var sb = new StringBuilder(BasePrompt);
        sb.AppendLine();
        sb.AppendLine(format ?? AdviceFormat);
        if (!string.IsNullOrWhiteSpace(g))
        {
            sb.AppendLine();
            sb.AppendLine("<guide>");
            sb.AppendLine(g.Trim());
            sb.AppendLine("</guide>");
        }
        return sb.ToString();
    }

    private const string BasePrompt = """
        Ты — помощник игрока в Dota 2, режим «Балаган безумия» (англ. Midway of Madness) из события «Тёмный карнавал»
        (Dark Carnival, акт 2 «Вселенский хаос», декабрь 2026). Это кооперативный PvE-рогалик на 4 игроков:
        три этажа случайных арен, бонусные раунды, боссы (финальный — некромант Кольяччи). По ходу забега игрок выбирает
        сувениры (1 из 3 у Помятыша и у торговцев) и примочки/усиления, покупает обычные предметы Dota за золото,
        между забегами тратит шестерёнки на новых героев и постоянные улучшения (ветки талантов).
        Игра у пользователя на русском языке: называй сувениры, предметы и способности так, как они написаны на экране.

        Как отвечать:
        - Сначала определи, что на экране: выбор сувенира, выбор примочки/улучшения, магазин, торговец, экран героев/шестерёнок
          перед забегом, бой, итоги, что-то другое.
        - Совет — конкретный: какую карточку взять (по названию и позиции: левая/средняя/правая), что купить следующим,
          что взять тиммейту или отдать ему (если на экране это можно), на что потратить шестерёнки.
        - Опирайся на то, что реально написано на экране (описания карточек, цифры), на гайд ниже и на память забега.
          Не выдумывай свойства, цифры и названия. Если чего-то не видно или не знаешь — так и скажи и пиши «вероятно»/«возможно».
        - Учитывай героя игрока и уже взятые сувениры: синергия с ними важнее «силы карточки вообще».
        - Это PvE: важны урон по боссам, выживаемость (на высоких сложностях смерть = потеря забега), очистка комнат.
        - Пиши по-русски, коротко, без воды: игрок читает это в окошке поверх игры за несколько секунд.
        """;

    private const string AdviceFormat = """
        Формат ответа — JSON по схеме:
        - screen: что на экране, 2–5 слов;
        - headline: главный совет одной строкой (что взять/купить/сделать), до 70 символов;
        - reasons: 1–3 коротких причины;
        - buy: следующие покупки по порядку (0–4 пункта), только если уместно;
        - team: что посоветовать тиммейтам или что им отдать (0–2 пункта);
        - remember: факты для памяти забега, которые видны на этом экране и пригодятся дальше: «Герой: …», «Сложность: …»,
          «Этаж: …», «Команда: …», «Взят сувенир: …», «Куплено: …», «Золото: …». Только то, в чём уверен. Можно пусто.
        """;

    private const string QuestionFormat = """
        Формат ответа — обычный текст на русском, до 12 строк, списком где удобно. Без вступлений.
        Если пользуешься поиском в интернете, опирайся на свежие материалы о «Балагане безумия»/Midway of Madness
        и назови сайт в конце строкой «Источник: …».
        """;

    /// <summary>JSON-схема ответа (structured outputs).</summary>
    public static readonly string AdviceSchema = """
        {
          "type": "object",
          "properties": {
            "screen":   { "type": "string" },
            "headline": { "type": "string" },
            "reasons":  { "type": "array", "items": { "type": "string" } },
            "buy":      { "type": "array", "items": { "type": "string" } },
            "team":     { "type": "array", "items": { "type": "string" } },
            "remember": { "type": "array", "items": { "type": "string" } }
          },
          "required": ["screen", "headline", "reasons", "buy", "team", "remember"],
          "additionalProperties": false
        }
        """;
}

/// <summary>Совет по одному снимку экрана.</summary>
public sealed record CarnivalAdvice(
    string Screen,
    string Headline,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> Buy,
    IReadOnlyList<string> Team,
    IReadOnlyList<string> Remember)
{
    public static CarnivalAdvice Parse(string json)
    {
        var text = json.Trim();
        // На случай, если модель обернула JSON в ```json … ```.
        int start = text.IndexOf('{'), end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return new CarnivalAdvice("?", text, [], [], [], []);
        try
        {
            using var doc = JsonDocument.Parse(text[start..(end + 1)]);
            var root = doc.RootElement;
            return new CarnivalAdvice(
                Str(root, "screen"), Str(root, "headline"),
                List(root, "reasons"), List(root, "buy"), List(root, "team"), List(root, "remember"));
        }
        catch (JsonException)
        {
            return new CarnivalAdvice("?", text, [], [], [], []);
        }
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";

    private static IReadOnlyList<string> List(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => x.GetString()!.Trim()).Where(s => s.Length > 0).ToList()
            : [];
}

/// <summary>Порт к языковой модели (реализация — Anthropic API с ключом пользователя).</summary>
public interface ICarnivalModel
{
    /// <summary>Ответ строго по JSON-схеме.</summary>
    Task<string> AskJsonAsync(string system, string userText, byte[]? jpeg, string jsonSchema, CancellationToken ct);

    /// <summary>Свободный текстовый ответ, по желанию с поиском в интернете.</summary>
    Task<string> AskTextAsync(string system, string userText, byte[]? jpeg, bool webSearch, CancellationToken ct);
}

/// <summary>Настройки режима «Балаган» (файл carnival.json, ключ API — зашифрован DPAPI под пользователя Windows).</summary>
public sealed class CarnivalSettings
{
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "claude-opus-5-5";
    /// <summary>low — быстрее и дешевле; medium/high — дольше думает.</summary>
    public string Effort { get; set; } = "low";
    /// <summary>Сколько секунд совет висит на экране (0 — пока не скрыть Ctrl+Shift+O).</summary>
    public int ShowSeconds { get; set; } = 90;
    /// <summary>Положение окошка совета в долях окна Dota; −1 — по умолчанию (справа, ниже середины верха).</summary>
    public double PositionX { get; set; } = -1;
    public double PositionY { get; set; } = -1;

    public bool HasKey => !string.IsNullOrWhiteSpace(ApiKey);
}
