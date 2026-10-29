using MongoDB.Bson;
using MongoDB.Driver;
using states.Mongo.Documents;
using states.Services.FunnelService.Application;
using states.Mongo.Documents.Folders;
using states.Mongo.Documents.LeadEvents;
using states.Mongo.Documents.MassActions;
using states.Mongo.Documents.Outbox;
using states.Mongo.Documents.TenantTags;

namespace states.Mongo
{
    public class MongoBootstrapper
    {
        private readonly IMongoDatabase database;

        public MongoBootstrapper(IMongoDatabase database)
        {
            this.database = database;
        }

        public async Task Initialize(CancellationToken ct = default)
        {
            await CreateFunnelsCollection(ct);
            await CreateFunnelsIndexes(ct);
            await CreateLeadStatesCollection(ct);
            await CreateLeadStatesIndexes(ct);
            await CreateOutboxCollection(ct);
            await CreateOutboxIndexes(ct);
            await CreateFoldersCollection(ct);
            await CreateFoldersIndexes(ct);
            await CreateTenantTagsCollection(ct);
            await CreateTenantTagsIndexes(ct);
            await CreateActionTasksCollection(ct);
            await CreateActionTasksIndexes(ct);
            await CreatePushTasksCollection(ct);
            await CreatePushTasksIndexes(ct);
            await CreateLeadEventsCollection(ct);
            await CreateLeadEventsIndexes(ct);
            await CreateMassActionJobsCollection(ct);
            await CreateMassActionJobsIndexes(ct);
            await CreateMassActionTargetsCollection(ct);
            await CreateMassActionTargetsIndexes(ct);
        }

        #region collections
        private async Task CreateFunnelsCollection(CancellationToken ct)
        {
            var collectionNames = await database
                .ListCollectionNames()
                .ToListAsync(ct);

            if (collectionNames.Contains("funnels"))
                return;

            await database.CreateCollectionAsync("funnels", cancellationToken: ct);
        }

        private async Task CreateLeadStatesCollection(CancellationToken ct)
        {
            var collectionNames = await database
                .ListCollectionNames()
                .ToListAsync(ct);

            if (collectionNames.Contains("lead_states"))
                return;

            await database.CreateCollectionAsync("lead_states", cancellationToken: ct);
        }

        private async Task CreateOutboxCollection(CancellationToken ct)
        {
            var collectionNames = await database
                .ListCollectionNames()
                .ToListAsync(ct);

            if (collectionNames.Contains("outbox"))
                return;

            await database.CreateCollectionAsync("outbox", cancellationToken: ct);
        }
        #endregion

        private async Task CreateFoldersCollection(CancellationToken ct)
        {
            var collectionNames = await database
                .ListCollectionNames()
                .ToListAsync(ct);

            if (collectionNames.Contains("folders"))
                return;

            await database.CreateCollectionAsync("folders", cancellationToken: ct);
        }

        private async Task CreateTenantTagsCollection(CancellationToken ct)
        {
            var collectionNames = await database.ListCollectionNames().ToListAsync(ct);
            if (collectionNames.Contains("tenant_tags"))
                return;
            await database.CreateCollectionAsync("tenant_tags", cancellationToken: ct);
        }

        private async Task CreateActionTasksCollection(CancellationToken ct)
        {
            var collectionNames = await database.ListCollectionNames().ToListAsync(ct);
            if (collectionNames.Contains("action_tasks"))
                return;
            await database.CreateCollectionAsync("action_tasks", cancellationToken: ct);
        }

        private async Task CreatePushTasksCollection(CancellationToken ct)
        {
            var collectionNames = await database.ListCollectionNames().ToListAsync(ct);
            if (collectionNames.Contains("push_tasks"))
                return;
            await database.CreateCollectionAsync("push_tasks", cancellationToken: ct);
        }

        private async Task CreateLeadEventsCollection(CancellationToken ct)
        {
            var collectionNames = await database.ListCollectionNames().ToListAsync(ct);
            if (collectionNames.Contains("lead_events"))
                return;
            await database.CreateCollectionAsync("lead_events", cancellationToken: ct);
        }

        private async Task CreateMassActionJobsCollection(CancellationToken ct)
        {
            var collectionNames = await database.ListCollectionNames().ToListAsync(ct);
            if (collectionNames.Contains("mass_action_jobs"))
                return;
            await database.CreateCollectionAsync("mass_action_jobs", cancellationToken: ct);
        }

        private async Task CreateMassActionTargetsCollection(CancellationToken ct)
        {
            var collectionNames = await database.ListCollectionNames().ToListAsync(ct);
            if (collectionNames.Contains("mass_action_targets"))
                return;
            await database.CreateCollectionAsync("mass_action_targets", cancellationToken: ct);
        }

        #region indexes
        private async Task CreateFunnelsIndexes(CancellationToken ct)
        {
            var collection = database.GetCollection<FunnelDocument>("funnels");

            var indexes = new List<CreateIndexModel<FunnelDocument>>
            {
                new CreateIndexModel<FunnelDocument>(
                    Builders<FunnelDocument>.IndexKeys
                        .Ascending(x => x.TenantId)
                        .Descending(x => x.Id)),

                // Имя воронки уникально в спейсе без учёта регистра (strength 2).
                // Если в базе уже есть дубли, создание индекса упадёт и сервис не поднимется —
                // перед выкаткой дубли надо переименовать.
                new CreateIndexModel<FunnelDocument>(
                    Builders<FunnelDocument>.IndexKeys
                        .Ascending(x => x.TenantId)
                        .Ascending(x => x.SpaceId)
                        .Ascending(x => x.Name),
                    new CreateIndexOptions
                    {
                        Unique = true,
                        Collation = new Collation("en", strength: CollationStrength.Secondary)
                    }),

                // FindByName: глобальный поиск системной воронки-образца по имени (copy-to-tenant).
                new CreateIndexModel<FunnelDocument>(
                    Builders<FunnelDocument>.IndexKeys
                        .Ascending(x => x.Name))
            };

            await collection.Indexes.CreateManyAsync(indexes, cancellationToken: ct);
        }

        private async Task CreateLeadStatesIndexes(CancellationToken ct)
        {
            var collection = database.GetCollection<FunnelLeadState>("lead_states");

            // Устаревший уникальный индекс (funnelId, leadId) от старой версии кода — без tenantId.
            // Заменён на (tenantId, funnelId, leadId) ниже. Дропаем по имени, если остался.
            try
            {
                await collection.Indexes.DropOneAsync("funnelId_1_leadId_1", ct);
            }
            catch (MongoCommandException)
            {
                // индекса уже нет — ничего страшного
            }

            var indexes = new List<CreateIndexModel<FunnelLeadState>>
            {
                // один стейт на (тенант, воронка, лид); FunnelId=null — органика, тоже уникальна по (tenantId, null, leadId)
                new CreateIndexModel<FunnelLeadState>(
                    Builders<FunnelLeadState>.IndexKeys
                        .Ascending(x => x.TenantId)
                        .Ascending(x => x.FunnelId)
                        .Ascending(x => x.LeadId),
                    new CreateIndexOptions { Unique = true }),

                // GetLeadStateByChatId(tenantId, botId, chatId)
                new CreateIndexModel<FunnelLeadState>(
                    Builders<FunnelLeadState>.IndexKeys
                        .Ascending(x => x.TenantId)
                        .Ascending(x => x.BotId)
                        .Ascending(x => x.ChatId)),

                // GetLeadStateByChatId(tenantId, chatId)
                new CreateIndexModel<FunnelLeadState>(
                    Builders<FunnelLeadState>.IndexKeys
                        .Ascending(x => x.TenantId)
                        .Ascending(x => x.ChatId)),

                // GetLeadStatesByLeadId(tenantId, leadId)
                new CreateIndexModel<FunnelLeadState>(
                    Builders<FunnelLeadState>.IndexKeys
                        .Ascending(x => x.TenantId)
                        .Ascending(x => x.LeadId)),

                // UpdateLeadStateStatusByChatId / MarkBlockedByChatId фильтруют только по chatId,
                // без tenantId — составной (tenantId, chatId) здесь не работает, нужен отдельный индекс
                new CreateIndexModel<FunnelLeadState>(
                    Builders<FunnelLeadState>.IndexKeys
                        .Ascending(x => x.ChatId)),
            };

            await collection.Indexes.CreateManyAsync(indexes, cancellationToken: ct);
        }      

        private async Task CreateOutboxIndexes(CancellationToken ct)
        {
            var collection = database.GetCollection<OutboxDocument>("outbox");

            // Старый индекс (claimedAt, createdAt) не давал сортировку по createdAt для $or-фильтра
            // TakeNext — каждый поллинг сортировал весь бэклог в памяти. Дропаем по имени, если остался.
            try
            {
                await collection.Indexes.DropOneAsync("claimedAt_1_createdAt_1", ct);
            }
            catch (MongoCommandException)
            {
                // индекса уже нет — ничего страшного
            }

            var indexes = new List<CreateIndexModel<OutboxDocument>>
            {
                // TakeNext: скан в порядке createdAt, фильтр по claimedAt residual — первый матч
                // забирается сразу, без in-memory сортировки бэклога
                new CreateIndexModel<OutboxDocument>(
                    Builders<OutboxDocument>.IndexKeys
                        .Ascending(x => x.CreatedAt)),

                // HasOlderLeadState: «есть ли у чата более раннее событие» перед каждой публикацией
                new CreateIndexModel<OutboxDocument>(
                    Builders<OutboxDocument>.IndexKeys
                        .Ascending(x => x.ChatId)
                        .Ascending(x => x.Version))
            };

            await collection.Indexes.CreateManyAsync(indexes, cancellationToken: ct);
        }

        private async Task CreateFoldersIndexes(CancellationToken ct)
        {
            var collection = database.GetCollection<FolderDocument>("folders");

            var indexes = new List<CreateIndexModel<FolderDocument>>
            {
                // покрывает фильтр tenantId+funnelId и sort по order без in-memory сортировки
                new CreateIndexModel<FolderDocument>(
                    Builders<FolderDocument>.IndexKeys
                        .Ascending(x => x.TenantId)
                        .Ascending(x => x.FunnelId)
                        .Ascending(x => x.Order)),

                // Одну папку нельзя импортировать в воронку дважды. Unique + PARTIAL по
                // $type: в индексе только папки-копии с реальным guid'ом источника.
                // Существующие папки и обычные создания поля не имеют вовсе (BsonIgnoreIfNull)
                // и в индекс не попадают — билд на живой коллекции не упадёт и сервис на
                // старте не положит; $type вместо $exists дополнительно не пускает в индекс
                // и явный sourceFolderId: null, случись он от ручной правки (ср. инцидент
                // sparse-индекса eventId:null от 2026-08-18 — там спасал такой же partial).
                new CreateIndexModel<FolderDocument>(
                    Builders<FolderDocument>.IndexKeys
                        .Ascending("tenantId")
                        .Ascending("funnelId")
                        .Ascending("sourceFolderId"),
                    new CreateIndexOptions<FolderDocument>
                    {
                        Unique = true,
                        PartialFilterExpression = Builders<FolderDocument>.Filter.Type("sourceFolderId", BsonType.Binary),
                        Name = "unique_source_folder_per_funnel"
                    })
            };

            await collection.Indexes.CreateManyAsync(indexes, cancellationToken: ct);
        }

        private async Task CreateTenantTagsIndexes(CancellationToken ct)
        {
            var collection = database.GetCollection<TenantTag>("tenant_tags");

            var indexes = new List<CreateIndexModel<TenantTag>>
            {
                // TODO: сделать уникальным — CreateIfNeed полагается на upsert, и конкурентные вызовы
                // могут создать дубликат (tenantId, tagName). Риск низкий: операция редкая, выполняется
                // оператором вручную. Перевод в unique требует дропа/пересоздания индекса и проверки
                // базы на уже существующие дубликаты.
                new CreateIndexModel<TenantTag>(
                    Builders<TenantTag>.IndexKeys
                        .Ascending(x => x.TenantId)
                        .Ascending(x => x.TagName)),

                // UpdateTenantTagName / DecreaseTenantTagUsage фильтруют по tagId (не по _id)
                new CreateIndexModel<TenantTag>(
                    Builders<TenantTag>.IndexKeys
                        .Ascending(x => x.TagId))
            };

            await collection.Indexes.CreateManyAsync(indexes, cancellationToken: ct);
        }

        private async Task CreateActionTasksIndexes(CancellationToken ct)
        {
            var collection = database.GetCollection<ActionTaskDocument>("action_tasks");

            // Индекс переименован (был unique_pending_ai_reply_per_lead): старый покрывал только
            // Pending и оставлял дыру, пока задача уже забрана в работу (InProgress) — за это время
            // мог создаться дублирующий AiReply. Дропаем старый по имени, если ещё остался.
            try
            {
                await collection.Indexes.DropOneAsync("unique_pending_ai_reply_per_lead", ct);
            }
            catch (MongoCommandException)
            {
                // индекса уже нет — ничего страшного
            }

            var indexes = new List<CreateIndexModel<ActionTaskDocument>>
            {
                // ClaimNext: фильтр Status=Pending + ScheduledAt<=Now, сортировка по ScheduledAt
                new CreateIndexModel<ActionTaskDocument>(
                    Builders<ActionTaskDocument>.IndexKeys
                        .Ascending(x => x.Status)
                        .Ascending(x => x.ScheduledAt)),

                // CancelPendingByLead / UnlockNext: фильтр по LeadStateId
                new CreateIndexModel<ActionTaskDocument>(
                    Builders<ActionTaskDocument>.IndexKeys
                        .Ascending(x => x.LeadStateId)
                        .Ascending(x => x.NodeId)),

                // Гарантирует не более одного активного (Pending или уже забранного в работу) AiReply на лида
                new CreateIndexModel<ActionTaskDocument>(
                    Builders<ActionTaskDocument>.IndexKeys
                        .Ascending(x => x.LeadStateId)
                        .Ascending(x => x.Type),
                    new CreateIndexOptions<ActionTaskDocument>
                    {
                        Unique = true,
                        PartialFilterExpression = Builders<ActionTaskDocument>.Filter.Or(
                            Builders<ActionTaskDocument>.Filter.And(
                                Builders<ActionTaskDocument>.Filter.Eq(x => x.Type, ActionType.AiReply),
                                Builders<ActionTaskDocument>.Filter.Eq(x => x.Status, ActionStatus.Pending)),
                            Builders<ActionTaskDocument>.Filter.And(
                                Builders<ActionTaskDocument>.Filter.Eq(x => x.Type, ActionType.AiReply),
                                Builders<ActionTaskDocument>.Filter.Eq(x => x.Status, ActionStatus.InProgress))
                        ),
                        Name = "unique_active_ai_reply_per_lead"
                    }),

                // Не более одного активного SendTyping на лида: TryInsertSendTypingTask вставляет
                // вслепую и глотает дубликат — O(1) без скана тасков лида, гонка конкурентных
                // входящих закрыта на уровне БД (filter-upsert без unique её не закрывал бы)
                new CreateIndexModel<ActionTaskDocument>(
                    Builders<ActionTaskDocument>.IndexKeys
                        .Ascending(x => x.LeadStateId)
                        .Ascending(x => x.Type),
                    new CreateIndexOptions<ActionTaskDocument>
                    {
                        Unique = true,
                        PartialFilterExpression = Builders<ActionTaskDocument>.Filter.Or(
                            Builders<ActionTaskDocument>.Filter.And(
                                Builders<ActionTaskDocument>.Filter.Eq(x => x.Type, ActionType.SendTyping),
                                Builders<ActionTaskDocument>.Filter.Eq(x => x.Status, ActionStatus.Pending)),
                            Builders<ActionTaskDocument>.Filter.And(
                                Builders<ActionTaskDocument>.Filter.Eq(x => x.Type, ActionType.SendTyping),
                                Builders<ActionTaskDocument>.Filter.Eq(x => x.Status, ActionStatus.InProgress))
                        ),
                        Name = "unique_active_send_typing_per_lead"
                    }),

                // UpsertPendingMarkReadTask / UpsertPendingAiRouterTask: фильтр
                // (leadStateId, type, status=Pending) на каждом входящем сообщении. Без этого
                // индекса запрос шёл по префиксу (leadStateId, nodeId) и сканировал все таски
                // лида, включая терминальные за 7 дней до TTL. Partial по Pending: в индексе
                // только живая очередь, он крошечный. Не unique — дедуп у этих упсертов свой.
                new CreateIndexModel<ActionTaskDocument>(
                    Builders<ActionTaskDocument>.IndexKeys
                        .Ascending(x => x.LeadStateId)
                        .Ascending(x => x.Type),
                    new CreateIndexOptions<ActionTaskDocument>
                    {
                        PartialFilterExpression = Builders<ActionTaskDocument>.Filter.Eq(
                            x => x.Status, ActionStatus.Pending),
                        Name = "pending_tasks_by_lead_and_type"
                    }),

                // TTL: терминальные таски (Completed/Failed/Cancelled) получают finishedAt и удаляются
                // Mongo автоматически спустя retention — коллекция не растёт бесконечно. Активные таски
                // поля не имеют и под TTL не попадают. При изменении срока Mongo кинет IndexOptionsConflict —
                // тогда сначала дропнуть индекс по имени (или collMod), как сделано выше для переименованного.
                new CreateIndexModel<ActionTaskDocument>(
                    Builders<ActionTaskDocument>.IndexKeys.Ascending(x => x.FinishedAt),
                    new CreateIndexOptions
                    {
                        ExpireAfter = TimeSpan.FromDays(7),
                        Name = "ttl_finished_action_tasks"
                    })
            };

            await collection.Indexes.CreateManyAsync(indexes, cancellationToken: ct);

            // Бэкфилл: терминальные таски, созданные до появления finishedAt, без него не удалятся
            // никогда. Идемпотентно — повторный старт ничего не перезапишет.
            var backfillFilter = Builders<ActionTaskDocument>.Filter.And(
                Builders<ActionTaskDocument>.Filter.In(x => x.Status,
                    new[] { ActionStatus.Completed, ActionStatus.Failed, ActionStatus.Cancelled }),
                Builders<ActionTaskDocument>.Filter.Eq(x => x.FinishedAt, null));

            await collection.UpdateManyAsync(
                backfillFilter,
                Builders<ActionTaskDocument>.Update.Set(x => x.FinishedAt, DateTime.UtcNow),
                cancellationToken: ct);
        }

        private async Task CreatePushTasksIndexes(CancellationToken ct)
        {
            var collection = database.GetCollection<PushTaskDocument>("push_tasks");

            var indexes = new List<CreateIndexModel<PushTaskDocument>>
            {
                // ClaimNext: фильтр Status=Pending + ScheduledAt<=Now, сортировка по ScheduledAt
                new CreateIndexModel<PushTaskDocument>(
                    Builders<PushTaskDocument>.IndexKeys
                        .Ascending(x => x.Status)
                        .Ascending(x => x.ScheduledAt)),

                // CancelPendingByLead / UnlockNext: фильтр по LeadStateId
                new CreateIndexModel<PushTaskDocument>(
                    Builders<PushTaskDocument>.IndexKeys
                        .Ascending(x => x.LeadStateId)
                        .Ascending(x => x.NodeId))
            };

            await collection.Indexes.CreateManyAsync(indexes, cancellationToken: ct);
        }

        private async Task CreateLeadEventsIndexes(CancellationToken ct)
        {
            var collection = database.GetCollection<LeadEventBaseDocument>("lead_events");

            // Первая версия дедупликационного индекса — unique+SPARSE (tenantId, eventId) — в расчёте,
            // что события без eventId в индекс не попадут. Для составного sparse-индекса это не так:
            // документ пропускается, только если у него нет НИ ОДНОГО поля ключа, а tenantId есть у всех.
            // События без eventId (BotActivation/Contact/...) индексировались как eventId:null, unique
            // разрешал одно такое на тенанта — второе падало E11000, обработчик Kafka обрывался до
            // EnterFunnel/MarkLeadBlocked, сообщение коммитилось и терялось (инцидент 2026-08-18).
            // Дропаем по имени, если остался; замена — partial-индекс ниже.
            try
            {
                await collection.Indexes.DropOneAsync("tenantId_1_eventId_1", ct);
            }
            catch (MongoCommandException)
            {
                // индекса уже нет — ничего страшного
            }

            var indexes = new List<CreateIndexModel<LeadEventBaseDocument>>
            {
                // GetByLead(tenantId, spaceId, leadId): покрывает фильтр и сортировку по createdAt в одном проходе
                new CreateIndexModel<LeadEventBaseDocument>(
                    Builders<LeadEventBaseDocument>.IndexKeys
                        .Ascending(x => x.TenantId)
                        .Ascending(x => x.SpaceId)
                        .Ascending(x => x.LeadId)
                        .Ascending(x => x.CreatedAt)),

                // ComputeDepositAggregates (пересчёт депозитных агрегатов в lead_states): фильтр по
                // tenantId+leadId без spaceId и сортировка по createdAt. Residual-фильтр по типу
                // события (_t) и статусу дешёвый — событий на одного лида немного.
                new CreateIndexModel<LeadEventBaseDocument>(
                    Builders<LeadEventBaseDocument>.IndexKeys
                        .Ascending(x => x.TenantId)
                        .Ascending(x => x.LeadId)
                        .Ascending(x => x.CreatedAt)),

                // Дедупликация по внешнему eventId: повторный/резюмированный прогон импорта миграции
                // (LeadEventsApplicationService.ImportEvents) и повторная доставка постбэков. Unique +
                // PARTIAL ($exists: true): под индекс и ограничение попадают только документы, у которых
                // поле eventId есть (события трекера: Registration/Sale/Resale/Commission/Withdraw* —
                // см. типы-наследники); события бота без eventId не индексируются вовсе, в отличие
                // от sparse (см. комментарий у дропа выше).
                // Имя задано явно: автогенерённое совпало бы с tenantId_1_eventId_1, и drop-by-name выше
                // сносил бы этот индекс на каждом старте.
                new CreateIndexModel<LeadEventBaseDocument>(
                    Builders<LeadEventBaseDocument>.IndexKeys
                        .Ascending("tenantId")
                        .Ascending("eventId"),
                    new CreateIndexOptions<LeadEventBaseDocument>
                    {
                        Unique = true,
                        PartialFilterExpression = Builders<LeadEventBaseDocument>.Filter.Exists("eventId"),
                        Name = "unique_external_eventId_per_tenant"
                    })
            };

            await collection.Indexes.CreateManyAsync(indexes, cancellationToken: ct);
        }

        private async Task CreateMassActionJobsIndexes(CancellationToken ct)
        {
            var collection = database.GetCollection<MassActionJobDocument>("mass_action_jobs");

            var indexes = new List<CreateIndexModel<MassActionJobDocument>>
            {
                // SearchJobs: (tenantId, spaceId) — скоуп доступа, keyset-курсор по _id desc
                // (In по spaceId + сортировка по _id: Mongo мёржит ветки индекса, residual
                // остаётся только фильтр по статусу — коллекция заданий маленькая)
                new CreateIndexModel<MassActionJobDocument>(
                    Builders<MassActionJobDocument>.IndexKeys
                        .Ascending(x => x.TenantId)
                        .Ascending(x => x.SpaceId)
                        .Descending(x => x.Id)),

                // GetActiveJobs / GetCancelledUnpurgedJobs / HasActiveJob — коллекция маленькая,
                // одного индекса по статусу достаточно
                new CreateIndexModel<MassActionJobDocument>(
                    Builders<MassActionJobDocument>.IndexKeys
                        .Ascending(x => x.Status)),

                // Идемпотентность создания: unique + PARTIAL по $type string — документы без
                // ключа (создание без защиты от дабл-сабмита) в индекс не попадают вовсе
                // (тот же приём, что unique_source_folder_per_funnel выше: $type, не $exists,
                // чтобы явный null от ручной правки тоже не попал под ограничение)
                new CreateIndexModel<MassActionJobDocument>(
                    Builders<MassActionJobDocument>.IndexKeys
                        .Ascending("tenantId")
                        .Ascending("idempotencyKey"),
                    new CreateIndexOptions<MassActionJobDocument>
                    {
                        Unique = true,
                        PartialFilterExpression = Builders<MassActionJobDocument>.Filter.Type("idempotencyKey", BsonType.String),
                        Name = "unique_idempotency_key_per_tenant"
                    })
            };

            await collection.Indexes.CreateManyAsync(indexes, cancellationToken: ct);
        }

        private async Task CreateMassActionTargetsIndexes(CancellationToken ct)
        {
            var collection = database.GetCollection<MassActionTargetDocument>("mass_action_targets");

            var indexes = new List<CreateIndexModel<MassActionTargetDocument>>
            {
                // ClaimNextTarget: фильтр (jobId, status=Pending) + сортировка по _id — первый матч
                // забирается без in-memory сортировки; он же кроет CountTargets и SearchTargets
                new CreateIndexModel<MassActionTargetDocument>(
                    Builders<MassActionTargetDocument>.IndexKeys
                        .Ascending(x => x.JobId)
                        .Ascending(x => x.Status)
                        .Ascending(x => x.Id)),

                // Идемпотентность вставки целей: повтор пачки после обрыва (или повтор создания
                // с тем же jobId) не плодит дублей — InsertMany ordered:false глотает E11000
                new CreateIndexModel<MassActionTargetDocument>(
                    Builders<MassActionTargetDocument>.IndexKeys
                        .Ascending(x => x.JobId)
                        .Ascending(x => x.ChatId),
                    new CreateIndexOptions { Unique = true, Name = "unique_chat_per_job" }),

                // ReclaimStuckTargets: глобальный проход по зависшим InProgress
                new CreateIndexModel<MassActionTargetDocument>(
                    Builders<MassActionTargetDocument>.IndexKeys
                        .Ascending(x => x.Status)
                        .Ascending(x => x.ClaimedAt)),

                // TTL 90 дней по createdAt (не processedAt): уходят и осиротевшие цели упавшего
                // создания, которых никто не обработает. При изменении срока Mongo кинет
                // IndexOptionsConflict — сначала дропнуть по имени (см. ttl_finished_action_tasks)
                new CreateIndexModel<MassActionTargetDocument>(
                    Builders<MassActionTargetDocument>.IndexKeys.Ascending(x => x.CreatedAt),
                    new CreateIndexOptions
                    {
                        ExpireAfter = TimeSpan.FromDays(90),
                        Name = "ttl_mass_action_targets"
                    })
            };

            await collection.Indexes.CreateManyAsync(indexes, cancellationToken: ct);
        }

        #endregion
    }
}
