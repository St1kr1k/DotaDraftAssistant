using DraftAssistant.Application.Abstractions;
using DraftAssistant.Application.Carnival;
using Xunit;

namespace DraftAssistant.Tests;

public class CarnivalAdvisorTests
{
    private sealed class FakeModel(params string[] replies) : ICarnivalModel
    {
        private int _i;
        public List<string> Systems { get; } = [];
        public List<string> Texts { get; } = [];
        public List<byte[]?> Images { get; } = [];

        public Task<string> AskJsonAsync(string system, string userText, byte[]? jpeg, string jsonSchema, CancellationToken ct)
        {
            Systems.Add(system);
            Texts.Add(userText);
            Images.Add(jpeg);
            return Task.FromResult(replies[Math.Min(_i++, replies.Length - 1)]);
        }

        public Task<string> AskTextAsync(string system, string userText, byte[]? jpeg, bool webSearch, CancellationToken ct)
        {
            Systems.Add(system);
            Texts.Add(userText);
            Images.Add(jpeg);
            return Task.FromResult(" ответ ");
        }
    }

    private const string Reply1 = """
        {"screen":"выбор сувенира","headline":"Бери правый: Napalm Array","reasons":["усиливает Flak Cannon"],
         "buy":["Daedalus"],"team":[],"remember":["Герой: Gyrocopter","Взят сувенир: Napalm Array"]}
        """;

    private const string Reply2 = """
        ```json
        {"screen":"магазин","headline":"Копи на Satanic","reasons":[],"buy":[],"team":["Venomancer — защитный сувенир"],
         "remember":["Герой: Gyrocopter","Сложность: Шут"]}
        ```
        """;

    [Fact]
    public async Task Parses_advice_and_sends_image_and_guide()
    {
        var model = new FakeModel(Reply1);
        var advisor = new CarnivalAdvisor(model, () => "ГАЙД-ТЕКСТ", NullLog.Instance);

        var advice = await advisor.AdviseAsync([1, 2, 3], CancellationToken.None);

        Assert.Equal("выбор сувенира", advice.Screen);
        Assert.Equal("Бери правый: Napalm Array", advice.Headline);
        Assert.Equal(["Daedalus"], advice.Buy);
        Assert.Contains("ГАЙД-ТЕКСТ", model.Systems[0]);
        Assert.Equal(new byte[] { 1, 2, 3 }, model.Images[0]);
    }

    [Fact]
    public async Task Remembers_run_facts_and_passes_them_next_time()
    {
        var model = new FakeModel(Reply1, Reply2);
        var advisor = new CarnivalAdvisor(model, () => "", NullLog.Instance);

        await advisor.AdviseAsync([1], CancellationToken.None);
        var second = await advisor.AdviseAsync([1], CancellationToken.None);

        Assert.Contains("Napalm Array", model.Texts[1]);
        Assert.Equal("Копи на Satanic", second.Headline); // JSON внутри ```json … ``` тоже разбирается
        // «Герой: …» не дублируется, новые факты добавляются.
        Assert.Single(advisor.Memory, m => m.StartsWith("Герой:"));
        Assert.Contains("Сложность: Шут", advisor.Memory);
        Assert.Contains("Взят сувенир: Napalm Array", advisor.Memory);
    }

    [Fact]
    public async Task New_run_clears_memory()
    {
        var advisor = new CarnivalAdvisor(new FakeModel(Reply1), () => "", NullLog.Instance);
        await advisor.AdviseAsync([1], CancellationToken.None);
        advisor.AddNote("Команда: Axe, Venomancer");
        Assert.Equal(3, advisor.Memory.Count);

        advisor.ResetRun();

        Assert.Empty(advisor.Memory);
    }

    [Fact]
    public void Garbage_reply_becomes_headline_instead_of_crash()
    {
        var a = CarnivalAdvice.Parse("не JSON вовсе");
        Assert.Equal("не JSON вовсе", a.Headline);
        Assert.Empty(a.Reasons);
    }

    [Fact]
    public async Task Question_is_plain_text()
    {
        var model = new FakeModel(Reply1);
        var advisor = new CarnivalAdvisor(model, () => "", NullLog.Instance);
        Assert.Equal("ответ", await advisor.AskAsync("Кого открыть первым?", null, true, CancellationToken.None));
        Assert.StartsWith("Кого открыть первым?", model.Texts[0]);
    }
}
