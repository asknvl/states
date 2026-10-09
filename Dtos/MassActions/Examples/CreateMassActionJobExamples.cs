using System.Text.Json;
using states.Services.CampaignService;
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
        private static readonly Guid TenantId = new("01a00ff3-bcac-77a7-9c28-d6b62b3fefc5");
        private static readonly Guid SpaceId = new("01a00fdc-de87-77a9-8e69-37f7f45f7450");
        private static readonly Guid BotId = new("01a0119d-6978-7ad4-855e-5123a117e49d");
        private static readonly Guid FunnelId = new("01a0397a-e09d-724e-860c-08875a51256c");
        private static readonly Guid FlowId = new("019e59b3-f079-763c-8cea-2fb75515f276");
        private static readonly Guid NodeId = new("019e59b3-f082-716d-9c76-be84ee71c67c");
        private static readonly Guid AuthorId = new("0195930e-84a0-7e12-8d3a-1b5c9f4e7a05");
        private static readonly Guid ChatId = new("01a03983-532c-7514-8fe4-a0c020eed1a9");
        private static readonly Guid NewTagId = new("01a00ffc-36ad-730e-bd0c-f2a3a48ff160");       // NEW
        private static readonly Guid MigrationTagId = new("01a01aee-caef-7310-8b9a-f79ed5d9f4ce"); // migration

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
                Name = "Bind campaign",
                Summary = "Привязать лидов к кампании и запустить по её флоу (Paid | Organic)",
                Description = "Лид без кампании — регистрируется в campaigns (подписки/статистика), получает кампанию " +
                              "и входит в воронку выбранного флоу. Чат вовсе без лида (трафик пришёл до настройки " +
                              "кампании) — лид создаётся с нуля: leadId выдаёт campaigns, вход через обычный EnterFunnel, " +
                              "дальше полный функционал атрибутированного лида (без полей атрибуции). " +
                              "Уже привязанный к какой-либо кампании — Skipped, перепривязки нет. Flow выбирает оператор.",
                Value = Base("Органика в кампанию", new MassActionChangesDto
                {
                    Move = new BindCampaignMove(
                        CampaignId: new Guid("018f4e60-cccc-7000-8000-000000000030"),
                        Flow: CampaignBindTrafficType.Organic)
                }, defaultFilter: JsonSerializer.SerializeToElement(new
                {
                    leadStatuses = new[] { "Manual" }
                }))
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
                Name = "Remove tag from all",
                Summary = "Снять тег migration у всех чатов скоупа",
                Description = "Оба фильтра null — выборка «весь скоуп» (спейс + боты задания). У кого тега нет — Unchanged без события. " +
                              "Парный пример Add tag back возвращает тот же тег обратно.",
                Value = Base("Снять migration у всех", new MassActionChangesDto
                {
                    RemoveTagIds = [MigrationTagId]
                })
            };

            yield return new SwaggerExample<CreateMassActionJobDto>
            {
                Name = "Add tag back",
                Summary = "Вернуть тег migration всем чатам скоупа",
                Description = "Обратная операция к Remove tag from all: тот же тег, та же выборка. Имя тега сервер резолвит " +
                              "из словаря тенантных тегов на момент создания; несуществующий id — 400. У кого тег уже стоит — Unchanged.",
                Value = Base("Вернуть migration всем", new MassActionChangesDto
                {
                    AddTagIds = [MigrationTagId]
                })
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
                              "Здесь: лиды воронки БЕЗ тега NEW, у которых депозит больше 100 ИЛИ есть postback-параметр ftd.",
                Value = Base("Дожим недоплативших", new MassActionChangesDto
                {
                    Move = new RepeatCurrentNodeMove()
                }, smartFilter: JsonSerializer.SerializeToElement(new
                {
                    type = "and",
                    children = new object[]
                    {
                        new { type = "funnel", @operator = "IsAnyOf", values = new[] { FunnelId } },
                        new { type = "tags", @operator = "HasNoneOf", values = new[] { NewTagId } },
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
                    AddTagIds = [NewTagId]
                }, selectAll: false, includeChatIds: [ChatId])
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
                }), excludeChatIds: [ChatId])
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
                    RemoveTagIds = [MigrationTagId],
                    AddTagIds = [NewTagId],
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
