using System.Text.Json.Serialization;

namespace states.Dtos.LeadEvents
{
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "eventType")]
    [JsonDerivedType(typeof(BotActivationEventDto), "BotActivation")]
    [JsonDerivedType(typeof(BotDeactivationEventDto), "BotDeactivation")]
    [JsonDerivedType(typeof(ChannelSubscriptionEventDto), "ChannelSubscribtion")]
    [JsonDerivedType(typeof(ContactEventDto), "Contact")]
    [JsonDerivedType(typeof(RegistrationEventDto), "Registration")]
    [JsonDerivedType(typeof(SaleEventDto), "Sale")]
    [JsonDerivedType(typeof(ResaleEventDto), "Resale")]
    [JsonDerivedType(typeof(CommissionEventDto), "Commission")]
    [JsonDerivedType(typeof(WithdrawPendingEventDto), "WithdrawPending")]
    [JsonDerivedType(typeof(WithdrawFailedEventDto), "WithdrawFailed")]
    [JsonDerivedType(typeof(WithdrawSucceededEventDto), "WithdrawSucceeded")]
    public abstract record LeadEventBaseDto(
        Guid Id,
        Guid TenantId,
        Guid SpaceId,
        string LeadId,
        DateTime CreatedAt);
}
