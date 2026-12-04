using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using DraftAssistant.Application.Carnival;

namespace DraftAssistant.Infrastructure.Carnival;

/// <summary>
/// Claude (Anthropic API) с ключом самого пользователя. Ключ в программу не зашит:
/// его вводят в разделе «Балаган», хранится он зашифрованным в %APPDATA%.
/// </summary>
public sealed class AnthropicCarnivalModel(Func<CarnivalSettings> settings) : ICarnivalModel
{
    private const string FallbackBeta = "server-side-fallback-2026-07-01";

    private AnthropicClient? _client;
    private string? _clientKey;

    private AnthropicClient Client()
    {
        var key = settings().ApiKey.Trim();
        if (key.Length == 0) throw new InvalidOperationException("Не задан ключ API (раздел «Балаган»)");
        if (_client is null || _clientKey != key)
        {
            _client = new AnthropicClient { ApiKey = key, Timeout = TimeSpan.FromSeconds(90) };
            _clientKey = key;
        }
        return _client;
    }

    public async Task<string> AskJsonAsync(string system, string userText, byte[]? jpeg, string jsonSchema, CancellationToken ct)
    {
        var s = settings();
        using var schema = JsonDocument.Parse(jsonSchema);
        var props = schema.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());

        var response = await Call(new MessageCreateParams
        {
            Model = s.Model,
            MaxTokens = 16000,
            Betas = [FallbackBeta],
            Fallbacks = new Default(),
            System = system,
            OutputConfig = new BetaOutputConfig
            {
                Effort = ParseEffort(s.Effort),
                Format = new BetaJsonOutputFormat { Schema = props },
            },
            Messages = [new BetaUserMessageParam { Content = Content(userText, jpeg) }],
        }, ct).ConfigureAwait(false);

        return TextOf(response);
    }

    public async Task<string> AskTextAsync(string system, string userText, byte[]? jpeg, bool webSearch, CancellationToken ct)
    {
        var s = settings();
        var request = new MessageCreateParams
        {
            Model = s.Model,
            MaxTokens = 16000,
            Betas = [FallbackBeta],
            Fallbacks = new Default(),
            System = system,
            OutputConfig = new BetaOutputConfig { Effort = ParseEffort(s.Effort) },
            Messages = [new BetaUserMessageParam { Content = Content(userText, jpeg) }],
        };
        if (webSearch)
            request = request with { Tools = [new BetaToolUnion(new BetaWebSearchTool20260318 { MaxUses = 4 })] };

        var response = await Call(request, ct).ConfigureAwait(false);
        return TextOf(response);
    }

    /// <summary>Ошибки API → понятный текст для окошка.</summary>
    private async Task<BetaMessage> Call(MessageCreateParams request, CancellationToken ct)
    {
        try
        {
            return await Client().Beta.Messages.Create(request, ct).ConfigureAwait(false);
        }
        catch (AnthropicUnauthorizedException) { throw new InvalidOperationException("Ключ API не подошёл — проверьте его в разделе «Балаган»"); }
        catch (AnthropicPaymentRequiredException) { throw new InvalidOperationException("На балансе Anthropic закончились деньги"); }
        catch (AnthropicForbiddenException ex) { throw new InvalidOperationException($"Доступ запрещён: {ex.Message}"); }
        catch (AnthropicRateLimitException) { throw new InvalidOperationException("Слишком много запросов — подождите минуту"); }
        catch (AnthropicOverloadedException) { throw new InvalidOperationException("Серверы Anthropic перегружены — попробуйте ещё раз"); }
        catch (AnthropicBadRequestException ex) { throw new InvalidOperationException($"Запрос отклонён: {ex.Message}"); }
        catch (AnthropicIOException) { throw new InvalidOperationException("Нет связи с api.anthropic.com"); }
        catch (AnthropicRequestTimeoutException) { throw new InvalidOperationException("Модель не ответила вовремя — попробуйте ещё раз"); }
    }

    private static List<BetaContentBlockParam> Content(string text, byte[]? jpeg)
    {
        var blocks = new List<BetaContentBlockParam>();
        if (jpeg is { Length: > 0 })
            blocks.Add(new BetaImageBlockParam
            {
                Source = new BetaBase64ImageSource { Data = Convert.ToBase64String(jpeg), MediaType = MediaType.ImageJpeg },
            });
        blocks.Add(new BetaTextBlockParam { Text = text });
        return blocks;
    }

    private static string TextOf(BetaMessage response)
    {
        if (response.StopReason is { } reason && reason == BetaStopReason.Refusal)
            throw new InvalidOperationException("Модель отказалась отвечать на этот запрос");
        var sb = new StringBuilder();
        foreach (var block in response.Content)
            if (block.TryPickText(out var text)) sb.Append(text.Text);
        if (sb.Length == 0) throw new InvalidOperationException("Пустой ответ модели");
        return sb.ToString();
    }

    private static Effort ParseEffort(string value) => value.Trim().ToLowerInvariant() switch
    {
        "medium" => Effort.Medium,
        "high" => Effort.High,
        _ => Effort.Low,
    };
}
