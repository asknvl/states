using states.Dtos.Actions;
using states.Dtos.Edges;
using states.Dtos.Edges.Conditions;
using states.Dtos.Nodes;
using states.Services.FunnelService.Application;
using states.Services.LeadService;
using Swashbuckle.AspNetCore.Filters;

namespace states.Dtos.Funnels.Examples
{
    public class FlowExample : IMultipleExamplesProvider<object>
    {
        public IEnumerable<SwaggerExample<object>> GetExamples()
        {
            List<Tag> tags = new List<Tag>()
            {
                new Tag(
                    Id: new Guid("0195930e-84a1-7b6e-9c2d-13f7a4b8c901"),
                    Name: "Дурачок"
                ),
                new Tag(
                    Id: new Guid("0195930e-84a2-76d4-a1e9-2b6c9d0f3a57"),
                    Name: "FD"
                ),
                new Tag(
                    Id: new Guid("0195930e-84a3-7f81-b4c2-8e1a7d5f9b23"),
                    Name: "RD"
                )
            };

            var flow = new Flow(
                Id: new Guid("0195930e-84a4-72c9-8f3b-6a1d4e7c0b95"),
                Name: "Флоу 1",
                Nodes: new List<Node>()
                {
                    new Node(
                        Id: new Guid("0195e9f7-6c00-7a31-8b54-1f2c9d7e4a01"),
                        Type: "custom",
                        Position: new Position( 0, 0 ),
                        Data: new StartNodeData(
                            Label: "Старт",
                            FinishStatus: LeadFunnelStatus.Nothing
                        )
                    ),
                    new Node(
                        Id: new Guid("0195e9f7-6c01-7f82-9c13-2a7b4d8e5f02"),
                        Type: "custom",
                        Position: new Position( 0, 0 ),
                        Data: new ManageTagNodeData(
                            Label: "Тег1",
                            FinishStatus: LeadFunnelStatus.Nothing,
                            Actions: new List<ManageTagAction>()
                            {
                                new ManageTagAction(
                                    Id: new Guid("019d2068-5501-725e-9699-067c51b56937"),
                                    Delay: null,
                                    Operation: TagOperation.Add,
                                    TagId: tags[0].Id,
                                    ReplacementTagId: null
                                )
                            }
                        )
                    ),
                    new Node(
                        Id: new Guid("0195e9f7-6c02-71d4-a6b9-3c8e5f1a7d03"),
                        Type: "custom",
                        Position: new Position( 0, 0 ),
                        Data: new SendPresetNodeData(
                            Label: "Сообщение 1",
                            FinishStatus: LeadFunnelStatus.Nothing,
                            Actions: new List<SendPresetAction>()
                            {
                                new SendPresetAction(
                                    Id: new Guid("0195930e-84a6-79f2-b2d4-7e0a1c8f5b36"),
                                    Delay: TimeSpan.FromSeconds(2),
                                    PresetId: new Guid("4e53c6d3-199e-403b-bdbe-3b568d745647"),
                                    NeedPin: false
                                )
                            },
                            Pushes: new List<SendPushAction>()
                            {
                                new SendPushAction(
                                    Id: new Guid("0198e9f7-6c04-7a31-8b54-1f2c9d7e4a05"),
                                    Delay: TimeSpan.FromSeconds(5),
                                    PresetId: new Guid("4e53c6d3-199e-403b-bdbe-3b568d745647")
                                )
                            }
                        )
                    ),
                    new Node(
                        Id: new Guid("0195e9f7-6c03-7b95-8f21-4d9a6c2b8e04"),
                        Type: "custom",
                        Position: new Position( 0, 0 ),
                        Data: new SendPresetNodeData(
                            Label: "Сообщение 2",
                            FinishStatus: LeadFunnelStatus.Manual,
                            Actions: new List<SendPresetAction>()
                            {
                                new SendPresetAction(
                                    Id: new Guid("0195930e-84a8-7e5c-a3f1-4d9b6c0e2a78"),
                                    Delay: TimeSpan.FromSeconds(2),
                                    PresetId: new Guid("38d33986-f59e-40fd-aa83-9d220d5b62b3"),
                                    NeedPin: false
                                )
                            },
                            Pushes: new List<SendPushAction>()
                        )
                    ),
                    new Node(
                        Id: new Guid("0196e0f3-6f2c-7b4a-9d8e-4f2c1a7b9e03"),
                        Type: "custom",
                        Position: new Position( 0, 0 ),
                        Data: new AiReplyNodeData(
                            Label: "ИИ ответ",
                            FinishStatus: LeadFunnelStatus.Nothing,
                            Goal: "Чтобы все было хорошо",
                            Requirements: "Чтобы это было дешево",
                            Legend: "Чтобы ничего за это не было",
                            AdditionalInfo: "Ну все, приплыли",
                            Pushes: new List<SendPushAction>()
                        )
                    ),

                },
                Edges: new List<Edge>()
                {
                    new PassEdge(
                        Id: new Guid("0195930e-84a9-71d8-b7a4-9c2e5f1d3b64"),
                        Source: new Guid("0195e9f7-6c00-7a31-8b54-1f2c9d7e4a01"),
                        Target: new Guid("0195e9f7-6c01-7f82-9c13-2a7b4d8e5f02")
                    ),
                    new SplitEdge(
                        Id: new Guid("0195930e-84aa-7c63-8b1f-2d7a4e9c5f20"),
                        Source: new Guid("0195e9f7-6c01-7f82-9c13-2a7b4d8e5f02"),
                        Target: new Guid("0195e9f7-6c02-71d4-a6b9-3c8e5f1a7d03"),
                        Percentage: 50
                    ),
                    new SplitEdge(
                        Id: new Guid("0195930e-9340-7a91-8c4d-2f6b1e7a5032"),
                        Source: new Guid("0195e9f7-6c01-7f82-9c13-2a7b4d8e5f02"),
                        Target: new Guid("0195e9f7-6c03-7b95-8f21-4d9a6c2b8e04"),
                        Percentage: 50
                    ),
                    new PassEdge(
                        Id: new Guid("0196e0f4-1a5b-7c2d-9f31-7a8c2d4e6b90"),
                        Source: new Guid("0195e9f7-6c02-71d4-a6b9-3c8e5f1a7d03"),
                        Target: new Guid("0196e0f3-6f2c-7b4a-9d8e-4f2c1a7b9e03")                        
                    ),
                    new PassEdge(
                        Id: new Guid("0196e0f4-1a5c-739e-a2d7-5f1b8c0e3a64"),
                        Source: new Guid("0195e9f7-6c03-7b95-8f21-4d9a6c2b8e04"),
                        Target: new Guid("0196e0f3-6f2c-7b4a-9d8e-4f2c1a7b9e03")                        
                    )
                }
            );

            yield return new SwaggerExample<object>
            {
                Name = "Flow",
                Summary = "Add flow to funnel",
                Value = flow
            };

            // AiRouter flow: Start -> AiReply -> AddTag India / AddTag Russia
            var nodeStartId   = new Guid("0197a1b2-0001-7000-8000-000000000001");
            var nodeAiReplyId = new Guid("0197a1b2-0002-7000-8000-000000000002");
            var nodeIndiaId   = new Guid("0197a1b2-0003-7000-8000-000000000003");
            var nodeRussiaId  = new Guid("0197a1b2-0004-7000-8000-000000000004");

            var tagIndiaId  = new Guid("0197a1b2-0010-7000-8000-000000000010");
            var tagRussiaId = new Guid("0197a1b2-0011-7000-8000-000000000011");

            var aiRouterFlow = new Flow(
                Id: new Guid("0197a1b2-0000-7000-8000-000000000000"),
                Name: "AiRouter флоу",
                Nodes: new List<Node>()
                {
                    new Node(
                        Id: nodeStartId,
                        Type: "custom",
                        Position: new Position(0, 0),
                        Data: new StartNodeData(
                            Label: "Старт",
                            FinishStatus: LeadFunnelStatus.Nothing
                        )
                    ),
                    new Node(
                        Id: nodeAiReplyId,
                        Type: "custom",
                        Position: new Position(300, 0),
                        Data: new AiReplyNodeData(
                            Label: "ИИ ответ",
                            FinishStatus: LeadFunnelStatus.Nothing,
                            Goal: "Определить страну лида",
                            Requirements: "Спросить откуда лид",
                            Legend: null,
                            AdditionalInfo: null,
                            Pushes: new List<SendPushAction>()
                        )
                    ),
                    new Node(
                        Id: nodeIndiaId,
                        Type: "custom",
                        Position: new Position(600, -100),
                        Data: new ManageTagNodeData(
                            Label: "Тег Инди",
                            FinishStatus: LeadFunnelStatus.Nothing,
                            Actions: new List<ManageTagAction>()
                            {
                                new ManageTagAction(
                                    Id: new Guid("0197a1b2-0020-7000-8000-000000000020"),
                                    Delay: null,
                                    Operation: TagOperation.Add,
                                    TagId: tagIndiaId,
                                    ReplacementTagId: null
                                )
                            }
                        )
                    ),
                    new Node(
                        Id: nodeRussiaId,
                        Type: "custom",
                        Position: new Position(600, 100),
                        Data: new ManageTagNodeData(
                            Label: "Тег Россия",
                            FinishStatus: LeadFunnelStatus.Nothing,
                            Actions: new List<ManageTagAction>()
                            {
                                new ManageTagAction(
                                    Id: new Guid("0197a1b2-0021-7000-8000-000000000021"),
                                    Delay: null,
                                    Operation: TagOperation.Add,
                                    TagId: tagRussiaId,
                                    ReplacementTagId: null
                                )
                            }
                        )
                    ),
                },
                Edges: new List<Edge>()
                {
                    new PassEdge(
                        Id: new Guid("0197a1b2-0030-7000-8000-000000000030"),
                        Source: nodeStartId,
                        Target: nodeAiReplyId
                    ),
                    new AiRouterEdge(
                        Id: new Guid("0197a1b2-0031-7000-8000-000000000031"),
                        Source: nodeAiReplyId,
                        Target: nodeIndiaId,
                        Thesis: "Лид написал, что он из Индии",
                        TriggerOnce: true
                    ),
                    new AiRouterEdge(
                        Id: new Guid("0197a1b2-0032-7000-8000-000000000032"),
                        Source: nodeAiReplyId,
                        Target: nodeRussiaId,
                        Thesis: "Лид написал, что он из России",
                        TriggerOnce: true
                    ),
                }
            );

            yield return new SwaggerExample<object>
            {
                Name = "AiRouter Flow",
                Summary = "AiReply с двумя AiRouter edges на AddTag (Инди / Россия)",
                Value = aiRouterFlow
            };

            // Condition flow: Start -> Приветствие -> ветвление condition-гранями.
            // Грани проверяются по Order: 0 — тег FD И депозитов >= 2, 1 — тег Горячий;
            // Pass из той же ноды — else-ветка, если ни одно условие не совпало.
            var condStartId    = new Guid("0198c3d4-0001-7000-8000-000000000001");
            var condGreetingId = new Guid("0198c3d4-0002-7000-8000-000000000002");
            var condVipId      = new Guid("0198c3d4-0003-7000-8000-000000000003");
            var condTagId      = new Guid("0198c3d4-0004-7000-8000-000000000004");
            var condElseId     = new Guid("0198c3d4-0005-7000-8000-000000000005");

            var tagFdId  = new Guid("0198c3d4-0010-7000-8000-000000000010");
            var tagHotId = new Guid("0198c3d4-0011-7000-8000-000000000011");

            var conditionFlow = new Flow(
                Id: new Guid("0198c3d4-0000-7000-8000-000000000000"),
                Name: "Condition флоу",
                Nodes: new List<Node>()
                {
                    new Node(
                        Id: condStartId,
                        Type: "custom",
                        Position: new Position(0, 0),
                        Data: new StartNodeData(
                            Label: "Старт",
                            FinishStatus: LeadFunnelStatus.Nothing
                        )
                    ),
                    new Node(
                        Id: condGreetingId,
                        Type: "custom",
                        Position: new Position(300, 0),
                        Data: new SendPresetNodeData(
                            Label: "Приветствие",
                            FinishStatus: LeadFunnelStatus.Nothing,
                            Actions: new List<SendPresetAction>()
                            {
                                new SendPresetAction(
                                    Id: new Guid("0198c3d4-0020-7000-8000-000000000020"),
                                    Delay: TimeSpan.FromSeconds(2),
                                    PresetId: new Guid("4e53c6d3-199e-403b-bdbe-3b568d745647"),
                                    NeedPin: false
                                )
                            },
                            Pushes: new List<SendPushAction>()
                        )
                    ),
                    new Node(
                        Id: condVipId,
                        Type: "custom",
                        Position: new Position(600, -150),
                        Data: new SendPresetNodeData(
                            Label: "VIP ветка",
                            FinishStatus: LeadFunnelStatus.Manual,
                            Actions: new List<SendPresetAction>()
                            {
                                new SendPresetAction(
                                    Id: new Guid("0198c3d4-0021-7000-8000-000000000021"),
                                    Delay: TimeSpan.FromSeconds(2),
                                    PresetId: new Guid("38d33986-f59e-40fd-aa83-9d220d5b62b3"),
                                    NeedPin: false
                                )
                            },
                            Pushes: new List<SendPushAction>()
                        )
                    ),
                    new Node(
                        Id: condTagId,
                        Type: "custom",
                        Position: new Position(600, 0),
                        Data: new SendPresetNodeData(
                            Label: "Ветка по тегу",
                            FinishStatus: LeadFunnelStatus.Nothing,
                            Actions: new List<SendPresetAction>()
                            {
                                new SendPresetAction(
                                    Id: new Guid("0198c3d4-0022-7000-8000-000000000022"),
                                    Delay: TimeSpan.FromSeconds(2),
                                    PresetId: new Guid("4e53c6d3-199e-403b-bdbe-3b568d745647"),
                                    NeedPin: false
                                )
                            },
                            Pushes: new List<SendPushAction>()
                        )
                    ),
                    new Node(
                        Id: condElseId,
                        Type: "custom",
                        Position: new Position(600, 150),
                        Data: new SendPresetNodeData(
                            Label: "Остальные",
                            FinishStatus: LeadFunnelStatus.Nothing,
                            Actions: new List<SendPresetAction>()
                            {
                                new SendPresetAction(
                                    Id: new Guid("0198c3d4-0023-7000-8000-000000000023"),
                                    Delay: TimeSpan.FromSeconds(2),
                                    PresetId: new Guid("4e53c6d3-199e-403b-bdbe-3b568d745647"),
                                    NeedPin: false
                                )
                            },
                            Pushes: new List<SendPushAction>()
                        )
                    ),
                },
                Edges: new List<Edge>()
                {
                    new PassEdge(
                        Id: new Guid("0198c3d4-0030-7000-8000-000000000030"),
                        Source: condStartId,
                        Target: condGreetingId
                    ),
                    new ConditionEdge(
                        Id: new Guid("0198c3d4-0031-7000-8000-000000000031"),
                        Source: condGreetingId,
                        Target: condVipId,
                        Order: 0,
                        Condition: new AndGroup(new List<LeadCondition>()
                        {
                            new TagsCondition(
                                Operator: TagsFilterOperator.HasAnyOf,
                                Values: new List<Guid> { tagFdId }
                            ),
                            new DepositCountCondition(
                                Operator: NumberFilterOperator.GreaterThanOrEquals,
                                Value: 2
                            )
                        }),
                        Label: "FD и 2+ депозита"
                    ),
                    new ConditionEdge(
                        Id: new Guid("0198c3d4-0032-7000-8000-000000000032"),
                        Source: condGreetingId,
                        Target: condTagId,
                        Order: 1,
                        Condition: new TagsCondition(
                            Operator: TagsFilterOperator.HasAnyOf,
                            Values: new List<Guid> { tagHotId }
                        ),
                        Label: "Горячий"
                    ),
                    new PassEdge(
                        Id: new Guid("0198c3d4-0033-7000-8000-000000000033"),
                        Source: condGreetingId,
                        Target: condElseId
                    ),
                }
            );

            yield return new SwaggerExample<object>
            {
                Name = "Condition Flow",
                Summary = "Condition edges: Order 0 — тег FD И депозитов >= 2, Order 1 — тег Горячий; Pass — else-ветка",
                Value = conditionFlow
            };

            // Condition flow с вложенными группами (глубина групп <= 3):
            // Order 0: (тег FD И депозитов >= 2) ИЛИ (тег VIP И депозитов >= 5),
            // Order 1: тег FD И (депозитов >= 2 ИЛИ кампания X), Pass — else.
            var nestedStartId    = new Guid("0199a5b6-0001-7000-8000-000000000001");
            var nestedGreetingId = new Guid("0199a5b6-0002-7000-8000-000000000002");
            var nestedBigId      = new Guid("0199a5b6-0003-7000-8000-000000000003");
            var nestedFdId       = new Guid("0199a5b6-0004-7000-8000-000000000004");
            var nestedElseId     = new Guid("0199a5b6-0005-7000-8000-000000000005");

            var tagVipNestedId = new Guid("0199a5b6-0010-7000-8000-000000000010");
            var campaignXId    = new Guid("0199a5b6-0011-7000-8000-000000000011");

            var nestedConditionFlow = new Flow(
                Id: new Guid("0199a5b6-0000-7000-8000-000000000000"),
                Name: "Вложенные условия",
                Nodes: new List<Node>()
                {
                    new Node(
                        Id: nestedStartId,
                        Type: "custom",
                        Position: new Position(0, 0),
                        Data: new StartNodeData(
                            Label: "Старт",
                            FinishStatus: LeadFunnelStatus.Nothing
                        )
                    ),
                    new Node(
                        Id: nestedGreetingId,
                        Type: "custom",
                        Position: new Position(300, 0),
                        Data: new SendPresetNodeData(
                            Label: "Приветствие",
                            FinishStatus: LeadFunnelStatus.Nothing,
                            Actions: new List<SendPresetAction>()
                            {
                                new SendPresetAction(
                                    Id: new Guid("0199a5b6-0020-7000-8000-000000000020"),
                                    Delay: TimeSpan.FromSeconds(2),
                                    PresetId: new Guid("4e53c6d3-199e-403b-bdbe-3b568d745647"),
                                    NeedPin: false
                                )
                            },
                            Pushes: new List<SendPushAction>()
                        )
                    ),
                    new Node(
                        Id: nestedBigId,
                        Type: "custom",
                        Position: new Position(600, -150),
                        Data: new SendPresetNodeData(
                            Label: "Крупные депозиторы",
                            FinishStatus: LeadFunnelStatus.Manual,
                            Actions: new List<SendPresetAction>()
                            {
                                new SendPresetAction(
                                    Id: new Guid("0199a5b6-0021-7000-8000-000000000021"),
                                    Delay: TimeSpan.FromSeconds(2),
                                    PresetId: new Guid("38d33986-f59e-40fd-aa83-9d220d5b62b3"),
                                    NeedPin: false
                                )
                            },
                            Pushes: new List<SendPushAction>()
                        )
                    ),
                    new Node(
                        Id: nestedFdId,
                        Type: "custom",
                        Position: new Position(600, 0),
                        Data: new SendPresetNodeData(
                            Label: "FD ветка",
                            FinishStatus: LeadFunnelStatus.Nothing,
                            Actions: new List<SendPresetAction>()
                            {
                                new SendPresetAction(
                                    Id: new Guid("0199a5b6-0022-7000-8000-000000000022"),
                                    Delay: TimeSpan.FromSeconds(2),
                                    PresetId: new Guid("4e53c6d3-199e-403b-bdbe-3b568d745647"),
                                    NeedPin: false
                                )
                            },
                            Pushes: new List<SendPushAction>()
                        )
                    ),
                    new Node(
                        Id: nestedElseId,
                        Type: "custom",
                        Position: new Position(600, 150),
                        Data: new SendPresetNodeData(
                            Label: "Остальные",
                            FinishStatus: LeadFunnelStatus.Nothing,
                            Actions: new List<SendPresetAction>()
                            {
                                new SendPresetAction(
                                    Id: new Guid("0199a5b6-0023-7000-8000-000000000023"),
                                    Delay: TimeSpan.FromSeconds(2),
                                    PresetId: new Guid("4e53c6d3-199e-403b-bdbe-3b568d745647"),
                                    NeedPin: false
                                )
                            },
                            Pushes: new List<SendPushAction>()
                        )
                    ),
                },
                Edges: new List<Edge>()
                {
                    new PassEdge(
                        Id: new Guid("0199a5b6-0030-7000-8000-000000000030"),
                        Source: nestedStartId,
                        Target: nestedGreetingId
                    ),
                    new ConditionEdge(
                        Id: new Guid("0199a5b6-0031-7000-8000-000000000031"),
                        Source: nestedGreetingId,
                        Target: nestedBigId,
                        Order: 0,
                        Condition: new OrGroup(new List<LeadCondition>()
                        {
                            new AndGroup(new List<LeadCondition>()
                            {
                                new TagsCondition(
                                    Operator: TagsFilterOperator.HasAnyOf,
                                    Values: new List<Guid> { tagFdId }
                                ),
                                new DepositCountCondition(
                                    Operator: NumberFilterOperator.GreaterThanOrEquals,
                                    Value: 2
                                )
                            }),
                            new AndGroup(new List<LeadCondition>()
                            {
                                new TagsCondition(
                                    Operator: TagsFilterOperator.HasAnyOf,
                                    Values: new List<Guid> { tagVipNestedId }
                                ),
                                new DepositCountCondition(
                                    Operator: NumberFilterOperator.GreaterThanOrEquals,
                                    Value: 5
                                )
                            })
                        }),
                        Label: "FD 2+ или VIP 5+"
                    ),
                    new ConditionEdge(
                        Id: new Guid("0199a5b6-0032-7000-8000-000000000032"),
                        Source: nestedGreetingId,
                        Target: nestedFdId,
                        Order: 1,
                        Condition: new AndGroup(new List<LeadCondition>()
                        {
                            new TagsCondition(
                                Operator: TagsFilterOperator.HasAnyOf,
                                Values: new List<Guid> { tagFdId }
                            ),
                            new OrGroup(new List<LeadCondition>()
                            {
                                new DepositCountCondition(
                                    Operator: NumberFilterOperator.GreaterThanOrEquals,
                                    Value: 2
                                ),
                                new CampaignCondition(
                                    Operator: SetFilterOperator.IsAnyOf,
                                    Values: new List<Guid> { campaignXId }
                                )
                            })
                        }),
                        Label: "FD и (деп 2+ или кампания X)"
                    ),
                    new PassEdge(
                        Id: new Guid("0199a5b6-0033-7000-8000-000000000033"),
                        Source: nestedGreetingId,
                        Target: nestedElseId
                    ),
                }
            );

            yield return new SwaggerExample<object>
            {
                Name = "Nested Condition Flow",
                Summary = "Вложенные группы условий: or(and, and) и and(tags, or(depositCount, campaign)); глубина групп <= 3",
                Value = nestedConditionFlow
            };
        }
    }
}
