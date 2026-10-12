namespace states.Services.Events
{
    public static class EventTypes
    {
        //incoming
        public const string BotActivationStatusChanged = "subscription.bot.status.changed";
        public const string IncomingMessageSignal = "signal.message.new";
        public const string ChatDeleted = "chat.deleted";

        //outcoming
        public const string LeadStateCreated = "states.lead.created";
        public const string LeadFunnelPositionChanged = "states.lead.position.changed";
        public const string LeadStatusChanged = "states.lead.status.changed";
        public const string LeadTagChanged = "states.lead.tag.changed";
        public const string LeadTranslatorChanged = "states.lead.translator.changed";
        public const string LeadPostbackParametersChanged = "states.lead.postbackparameters.changed";
        public const string LeadDepositChanged = "states.lead.deposit.changed";
        public const string LeadCampaignChanged = "states.lead.campaign.changed";

        //outcoming: конверсии лидов (топик lead-conversion-events, консюмер — campaigns);
        //вид конверсии — дискриминатор в payload (LeadConversionType), а не тип конверта
        public const string LeadConversion = "lead.conversion";


    }
}
