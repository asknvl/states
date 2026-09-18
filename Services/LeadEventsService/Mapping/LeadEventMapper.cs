using states.Dtos.LeadEvents;
using states.Mongo.Documents.LeadEvents;

namespace states.Services.LeadEventsService.Mapping
{
    public static class LeadEventMapper
    {
        public static LeadEventBaseDto ToDto(this LeadEventBaseDocument document)
        {
            return document switch
            {
                BotActivationEventDocument x => new BotActivationEventDto(
                    x.Id, x.TenantId, x.SpaceId, x.LeadId, x.CreatedAt,
                    x.BotId),

                BotDeactivationEventDocument x => new BotDeactivationEventDto(
                    x.Id, x.TenantId, x.SpaceId, x.LeadId, x.CreatedAt,
                    x.BotId),

                ChannelSubscriptionEventDocument x => new ChannelSubscriptionEventDto(
                    x.Id, x.TenantId, x.SpaceId, x.LeadId, x.CreatedAt),

                ContactEventDocument x => new ContactEventDto(
                    x.Id, x.TenantId, x.SpaceId, x.LeadId, x.CreatedAt),

                RegistrationLeadEvent x => new RegistrationEventDto(
                    x.Id, x.TenantId, x.SpaceId, x.LeadId, x.CreatedAt, x.EventId, x.Status,
                    x.CurrencyCode),

                ResaleLeadEvent x => new ResaleEventDto(
                    x.Id, x.TenantId, x.SpaceId, x.LeadId, x.CreatedAt, x.EventId, x.Status,
                    x.DepositAmount, x.CurrencyCode),

                SaleLeadEvent x => new SaleEventDto(
                    x.Id, x.TenantId, x.SpaceId, x.LeadId, x.CreatedAt, x.EventId, x.Status,
                    x.DepositAmount, x.CurrencyCode),

                CommissionLeadEvent x => new CommissionEventDto(
                    x.Id, x.TenantId, x.SpaceId, x.LeadId, x.CreatedAt, x.EventId, x.Status,
                    x.Amount, x.CurrencyCode),

                WithdrawPendingLeadEvent x => new WithdrawPendingEventDto(
                    x.Id, x.TenantId, x.SpaceId, x.LeadId, x.CreatedAt, x.EventId, x.Status,
                    x.Amount, x.CurrencyCode),

                WithdrawFailedLeadEvent x => new WithdrawFailedEventDto(
                    x.Id, x.TenantId, x.SpaceId, x.LeadId, x.CreatedAt, x.EventId, x.Status,
                    x.Amount, x.CurrencyCode),

                WithdrawSucceededLeadEvent x => new WithdrawSucceededEventDto(
                    x.Id, x.TenantId, x.SpaceId, x.LeadId, x.CreatedAt, x.EventId, x.Status,
                    x.Amount, x.CurrencyCode),

                _ => throw new NotSupportedException($"Unsupported lead event document type: {document.GetType().Name}")
            };
        }
    }
}
