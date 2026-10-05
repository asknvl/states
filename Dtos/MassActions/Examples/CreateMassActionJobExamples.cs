using System.Text.Json;
using states.Dtos.Funnels;
using states.Services.LeadService;
using Swashbuckle.AspNetCore.Filters;

namespace states.Dtos.MassActions.Examples
{
    /// <summary>
    /// По примеру на каждый тип задания: три варианта движения, статус, теги, прочитка
    /// и комбинированное. Изменения комбинируются свободно — применяются к каждому лиду
    /// в порядке move → status → теги → markRead.
    /// </summary>
    public class CreateMassActionJobExamples : IMultipleExamplesProvider<CreateMassActionJobDto>
    {
        private static readonly Guid TenantId = new("018f3e2a-9c77-7c5b-b2a1-6f4e8d2c9a31");
        private static readonly Guid SpaceId = new("018f3e2a-9c77-7c5b-b2a1-6f4e8d2c9a32");
        private static readonly Guid BotId = new("0195930e-84a0-7e12-8d3a-1b5c9f4e7a01");
        private static readonly Guid FunnelId = new("0195930e-84a0-7e12-8d3a-1b5c9f4e7a02");
        private static readonly Guid FlowId = new("0195930e-84a0-7e12-8d3a-1b5c9f4e7a03");
        private static readonly Guid NodeId = new("0195930e-84a0-7e12-8d3a-1b5c9f4e7a04");
        private static readonly Guid AuthorId = new("0195930e-84a0-7e12-8d3a-1b5c9f4e7a05");
        private static readonly Guid VipTagId = new("0195930e-84a0-7e12-8d3a-1b5c9f4e7a06");
        private static readonly Guid ColdTagId = new("0195930e-84a0-7e12-8d3a-1b5c9f4e7a07");

        public IEnumerable<SwaggerExample<CreateMassActionJobDto>> GetExamples()
        {
            yield return new SwaggerExample<CreateMassActionJobDto>
            {
                Name = "Set position",
                Summary = "Перенести лидов на конкретную ноду",
                Description = "Лид, уже стоящий на целевой ноде, засчитывается как Unchanged — его действия не перезапускаются.",
                Value = Base("Перенос в прогрев", new MassActionChangesDto
                {
                    Move = new SetPositionMove(FunnelId, FlowId, NodeId)
                }, defaultFilter: JsonSerializer.SerializeToElement(new
                {
                    funnelIds = new[] { FunnelId },
                    leadStatuses = new[] { "Manual" }
                }))
            };

            yield return new SwaggerExample<CreateMassActionJobDto>
            {
                Name = "Repeat current node",
                Summary = "Повторить текущий степ (типовой кейс — лиды в Error)",
                Description = "Повторный вход в текущую ноду каждого лида: pending-таски отменяются, действия и пуши ноды выполняются ещё раз; статус Error при этом снимается статусом входа в ноду.",
                Value = Base("Перезапуск упавших лидов", new MassActionChangesDto
                {
                    Move = new RepeatCurrentNodeMove()
                }, defaultFilter: JsonSerializer.SerializeToElement(new
                {
                    leadStatuses = new[] { "Error" }
                }))
            };

            yield return new SwaggerExample<CreateMassActionJobDto>
            {
                Name = "Next node",
                Summary = "Перевести лидов на следующую ноду по воронке",
                Description = "Как естественный переход: по исходящим граням текущей ноды; нет граней — лид завершает воронку (Finished).",
                Value = Base("Протолкнуть зависших", new MassActionChangesDto
                {
                    Move = new NextNodeMove()
                })
            };

            yield return new SwaggerExample<CreateMassActionJobDto>
            {
                Name = "Set status",
                Summary = "Сменить статус (Manual | Finished | Waiting | Nothing)",
                Description = "Manual отдаёт лидов оператору и отменяет их ожидающую автоматику; Waiting/Nothing возвращают в автоматику (снять Error без перезапуска ноды).",
                Value = Base("Отдать оператору", new MassActionChangesDto
                {
                    Status = LeadFunnelStatus.Manual
                })
            };

            yield return new SwaggerExample<CreateMassActionJobDto>
            {
                Name = "Change tags",
                Summary = "Снять и поставить теги",
                Description = "Одно атомарное изменение на лида: одна версия, одно событие, одна строка истории. Теги уже в нужном состоянии — Unchanged без события.",
                Value = Base("Пометить VIP", new MassActionChangesDto
                {
                    RemoveTagIds = [ColdTagId],
                    AddTags = [new Tag(VipTagId, "VIP")]
                }, smartFilter: JsonSerializer.SerializeToElement(new
                {
                    type = "and",
                    children = new object[]
                    {
                        new { type = "depositSum", @operator = "GreaterThan", value = 500 }
                    }
                }))
            };

            yield return new SwaggerExample<CreateMassActionJobDto>
            {
                Name = "Mark read",
                Summary = "Пометить входящие прочитанными",
                Description = "Снимает бейджи непрочитанного: счётчики CRM и, для юзерботов, галочки в Telegram.",
                Value = Base("Прочитать всё", new MassActionChangesDto
                {
                    MarkRead = true
                })
            };

            yield return new SwaggerExample<CreateMassActionJobDto>
            {
                Name = "Smart filter audience",
                Summary = "Аудитория смарт-фильтром: дерево and/or, как в /chats/v2/search",
                Description = "Контракт дерева тот же, что у поля filter в /chats/v2/search: дискриминатор 'type' " +
                              "(обязательно первым полем узла), группы and/or вкладываются до глубины 3, до 30 условий. " +
                              "Здесь: лиды воронки БЕЗ тега VIP, у которых депозит больше 100 ИЛИ есть postback-параметр ftd.",
                Value = Base("Дожим недоплативших", new MassActionChangesDto
                {
                    Move = new RepeatCurrentNodeMove()
                }, smartFilter: JsonSerializer.SerializeToElement(new
                {
                    type = "and",
                    children = new object[]
                    {
                        new { type = "funnel", @operator = "IsAnyOf", values = new[] { FunnelId } },
                        new { type = "tags", @operator = "HasNoneOf", values = new[] { VipTagId } },
                        new { type = "status", @operator = "IsNoneOf", values = new[] { "Finished", "Blocked" } },
                        new
                        {
                            type = "or",
                            children = new object[]
                            {
                                new { type = "depositSum", @operator = "GreaterThan", value = 100 },
                                new { type = "postbackParameter", key = "ftd", @operator = "Exists" }
                            }
                        }
                    }
                }))
            };

            yield return new SwaggerExample<CreateMassActionJobDto>
            {
                Name = "Hand-picked chats",
                Summary = "Юзер отметил чаты руками: selectAll=false + includeChatIds",
                Description = "Фильтры игнорируются; id вне скоупа (спейс + боты задания) молча отсеиваются на стороне tgengine.",
                Value = Base("Тег избранным", new MassActionChangesDto
                {
                    AddTags = [new Tag(VipTagId, "VIP")]
                }, selectAll: false, includeChatIds:
                [
                    new Guid("018f4e60-aaaa-7000-8000-000000000010"),
                    new Guid("018f4e60-aaaa-7000-8000-000000000011")
                ])
            };

            yield return new SwaggerExample<CreateMassActionJobDto>
            {
                Name = "All minus excluded",
                Summary = "Все по фильтру, юзер снял галочки с двух чатов",
                Description = "Превью выборки в UI — тот же /chats/v2/search с тем же фильтром и скоупом; снятые галочки уезжают в excludeChatIds.",
                Value = Base("Прочитать всё, кроме двух", new MassActionChangesDto
                {
                    MarkRead = true
                }, defaultFilter: JsonSerializer.SerializeToElement(new
                {
                    funnelIds = new[] { FunnelId }
                }), excludeChatIds:
                [
                    new Guid("018f4e60-bbbb-7000-8000-000000000020"),
                    new Guid("018f4e60-bbbb-7000-8000-000000000021")
                ])
            };

            yield return new SwaggerExample<CreateMassActionJobDto>
            {
                Name = "Combined",
                Summary = "Всё сразу: перенос + статус + теги + прочитка",
                Description = "Применяется к каждому лиду последовательно: move → status → теги → markRead; явный статус перекрывает статус, который дала нода.",
                Value = Base("Реактивация базы", new MassActionChangesDto
                {
                    Move = new SetPositionMove(FunnelId, FlowId, NodeId),
                    Status = LeadFunnelStatus.Waiting,
                    RemoveTagIds = [ColdTagId],
                    AddTags = [new Tag(VipTagId, "Реактивация")],
                    MarkRead = true
                })
            };
        }

        private static CreateMassActionJobDto Base(
            string name,
            MassActionChangesDto changes,
            JsonElement? defaultFilter = null,
            JsonElement? smartFilter = null,
            bool selectAll = true,
            List<Guid>? includeChatIds = null,
            List<Guid>? excludeChatIds = null) => new()
        {
            TenantId = TenantId,
            SpaceId = SpaceId,
            BotIds = [BotId],
            Name = name,
            AuthorId = AuthorId,
            AuthorName = "Operator",
            Changes = changes,
            SelectAll = selectAll,
            IncludeChatIds = includeChatIds,
            ExcludeChatIds = excludeChatIds,
            DefaultFilter = defaultFilter,
            SmartFilter = smartFilter,
            IdempotencyKey = "4b1f2a52-3f6f-4f0e-9b1a-2a9a4f6e8d11"
        };
    }
}
