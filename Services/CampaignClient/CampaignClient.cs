using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using states.Services.Events.Consumers.LeadPostbackEvents;

namespace states.Services.CampaignService;

public class CampaignClient(HttpClient http, ILogger<CampaignClient> logger) : ICampaignClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // campaigns сериализует enum'ы строками (MigrationFrom: "None"/"Chatterfy") —
        // без конвертера десериализация FunnelEntryPoint падала бы на этом поле.
        Converters = { new JsonStringEnumConverter() }
    };

    //
    public async Task<FunnelEntryPoint> GetFunnelEntryPoint(
        Guid tenantId,
        Guid botId,
        Guid globalId,
        Guid spaceId,
        string? startParameter,
        CancellationToken ct)
    {
        var url = $"/leads/entry?tenantId={tenantId}&botId={botId}&globalId={globalId}&spaceId={spaceId}";

        if (!string.IsNullOrEmpty(startParameter))
            url += $"&startParameter={Uri.EscapeDataString(startParameter)}";

        HttpResponseMessage response;

        try
        {
            response = await http.GetAsync(url, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "CampaignClient request failed: {Url}", url);
            throw;
        }

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);

        return await JsonSerializer.DeserializeAsync<FunnelEntryPoint>(stream, JsonOptions, ct); //TODO разобраться тут чтобы всегда что-то возврашало
    }

    public async Task<TrackerFunnelEntryResult> GetTrackerFunnelEntryPoint(
        Guid tenantId,
        Guid botId,
        Guid globalId,
        Guid spaceId,
        string? startParameter,
        CancellationToken ct)
    {
        var url = $"/tracker/leads/entry?tenantId={tenantId}&botId={botId}&globalId={globalId}&spaceId={spaceId}";

        if (!string.IsNullOrEmpty(startParameter))
            url += $"&startParameter={Uri.EscapeDataString(startParameter)}";

        HttpResponseMessage response;

        try
        {
            response = await http.GetAsync(url, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "CampaignClient request failed: {Url}", url);
            throw;
        }

        // Трекер всегда отвечает 200 с исходом входа; любой другой статус — сбой запроса.
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);

        var result = await JsonSerializer.DeserializeAsync<TrackerFunnelEntryResult>(stream, JsonOptions, ct);

        // Исход Lead без лида — ответ не того формата: без поля outcome исход по умолчанию Lead.
        if (result is null || (result.Outcome == TrackerFunnelEntryOutcome.Lead && result.Entry is null))
            throw new InvalidOperationException("Tracker entry response has no outcome or no lead entry");

        return result;
    }

    public async Task<EntryPointDto?> GetTrackerAutoActionEntryPoint(
        Guid tenantId,
        string leadId,
        Guid botId,
        PostbackEventType postbackEventType,
        int depositCount,
        CancellationToken ct)
    {
        var url = $"/tracker/leads/autoaction?tenantId={tenantId}&leadId={Uri.EscapeDataString(leadId)}&botId={botId}&postbackEvent={postbackEventType}&depositCount={depositCount}";

        HttpResponseMessage response;

        try
        {
            response = await http.GetAsync(url, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "CampaignClient request failed: {Url}", url);
            throw;
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);

        return await JsonSerializer.DeserializeAsync<EntryPointDto>(stream, JsonOptions, ct);
    }

    public async Task<EntryPointDto?> GetAutoActionEntryPoint(
        Guid tenantId,
        Guid campaignId,
        PostbackEventType postbackEventType,
        int depositCount,
        CancellationToken ct)
    {
        var url = $"/leads/autoaction?tenantId={tenantId}&campaignId={campaignId}&postbackEvent={postbackEventType}&depositCount={depositCount}";

        HttpResponseMessage response;

        try
        {
            response = await http.GetAsync(url, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "CampaignClient request failed: {Url}", url);
            throw;
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);

        return await JsonSerializer.DeserializeAsync<EntryPointDto>(stream, JsonOptions, ct);
    }

    public async Task<CampaignBindInfoDto?> GetCampaignBindInfo(Guid tenantId, Guid campaignId, CancellationToken ct)
    {
        var url = $"/campaigns/{campaignId}?tenantId={tenantId}";

        HttpResponseMessage response;

        try
        {
            response = await http.GetAsync(url, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "CampaignClient request failed: {Url}", url);
            throw;
        }

        // 404 — не существует, чужая или удалена (Alive-фильтр campaigns)
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);

        return await JsonSerializer.DeserializeAsync<CampaignBindInfoDto>(stream, JsonOptions, ct);
    }

    public async Task<BindLeadResultDto> BindLead(
        Guid tenantId,
        Guid campaignId,
        CampaignBindTrafficType trafficType,
        string? leadId,
        Guid? globalId,
        Guid? botId,
        CancellationToken ct)
    {
        var url = "/leads/bind";

        HttpResponseMessage response;

        try
        {
            response = await http.PostAsJsonAsync(url, new
            {
                tenantId,
                campaignId,
                trafficType = trafficType.ToString(),
                leadId,
                globalId,
                botId
            }, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "CampaignClient request failed: {Url}", url);
            throw;
        }

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);

        return await JsonSerializer.DeserializeAsync<BindLeadResultDto>(stream, JsonOptions, ct)
            ?? throw new InvalidOperationException("BindLead returned null");
    }

    public async Task DeleteLead(Guid tenantId, string leadId, CancellationToken ct)
    {
        // Старые кампании и трекер хранят лидов раздельно — у каждого свой запрос.
        foreach (var path in new[] { "/leads", "/tracker/leads" })
        {
            var url = $"{path}/{Uri.EscapeDataString(leadId)}?tenantId={tenantId}";

            var response = await http.DeleteAsync(url, ct);
            response.EnsureSuccessStatusCode();
        }
    }
}
