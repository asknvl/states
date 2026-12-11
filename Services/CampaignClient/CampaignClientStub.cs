using states.Services.Events.Consumers.LeadPostbackEvents;

namespace states.Services.CampaignService;

public class CampaignClientStub : ICampaignClient
{
    public async Task<FunnelEntryPoint?> GetFunnelEntryPoint(
        Guid tenantId,
        Guid botId,
        Guid globalId,
        Guid spaceId,
        string? startParameter,
        CancellationToken ct)
    {

        //await Task.CompletedTask;

        //return new FunnelEntryPoint(
        //    LeadId: "1234567890ab",
        //    FunnelId: new Guid("019d1b99-da04-70ca-8620-cc2e7b316415"),
        //    FlowId: new Guid("0195930e-84a4-72c9-8f3b-6a1d4e7c0b95"),
        //    NodeId: new Guid("0195930e-84a5-7d37-a8b1-5c9e2f6d4a10"));

        throw new NotImplementedException();
    }

    public Task<TrackerFunnelEntryResult> GetTrackerFunnelEntryPoint(
        Guid tenantId,
        Guid botId,
        Guid globalId,
        Guid spaceId,
        string? startParameter,
        CancellationToken ct)
    {
        throw new NotImplementedException();
    }

    public Task<EntryPointDto?> GetTrackerAutoActionEntryPoint(
        Guid tenantId,
        string leadId,
        Guid botId,
        PostbackEventType postbackEventType,
        int depositCount,
        CancellationToken ct)
    {
        throw new NotImplementedException();
    }

    public Task<EntryPointDto?> GetAutoActionEntryPoint(
        Guid tenantId,
        Guid campaignId,
        PostbackEventType postbackEventType,
        int depositsCounter,
        CancellationToken ct)
    {
        throw new NotImplementedException();
    }

    public Task<CampaignBindInfoDto?> GetCampaignBindInfo(Guid tenantId, Guid campaignId, CancellationToken ct)
    {
        throw new NotImplementedException();
    }

    public Task<BindLeadResultDto> BindLead(
        Guid tenantId,
        Guid campaignId,
        CampaignBindTrafficType trafficType,
        string? leadId,
        Guid? globalId,
        Guid? botId,
        CancellationToken ct)
    {
        throw new NotImplementedException();
    }

    public Task DeleteLead(Guid tenantId, string leadId, CancellationToken ct)
    {
        throw new NotImplementedException();
    }
}