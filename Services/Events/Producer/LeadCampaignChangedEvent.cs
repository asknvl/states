using states.Services.Events.Producer.Payloads.LeadState;

namespace states.Services.Events.Producer
{
    public record LeadCampaignChangedEvent : Event<LeadCampaignChangedPayload>
    {
        public LeadCampaignChangedEvent(LeadCampaignChangedPayload payload)
            : base(EventTypes.LeadCampaignChanged, payload) { }
    }
}
