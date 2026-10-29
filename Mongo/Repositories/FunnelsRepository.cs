using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MongoDB.Driver.Linq;
using states.Exceptions.Funnels;
using states.Mongo.Documents;
using states.Services.FunnelService.Application;

namespace states.Mongo.Repositories
{
    public class FunnelsRepository : IFunnelsRepository
    {
        private readonly IMongoCollection<FunnelDocument> collection;

        public FunnelsRepository(MongoContext context)
        {
            collection = context.Funnels;
        }

        #region public
        // Уникальность имени в спейсе держит индекс (tenantId, spaceId, name) с коллацией без
        // учёта регистра; DuplicateKey здесь — только он, других уникальных индексов у воронок нет.
        public async Task Create(FunnelDocument document, CancellationToken ct)
        {
            try
            {
                await collection.InsertOneAsync(document, cancellationToken: ct);
            }
            catch (MongoWriteException ex) when (ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                throw new FunnelNameConflictException(
                    $"Funnel with name '{document.Name}' already exists in space '{document.SpaceId}'.");
            }
        }

        public async Task UpdateMetadata(Guid funnelId, string name, string? description, CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId);
            var update = Builders<FunnelDocument>.Update
                .Set(x => x.Name, name)
                .Set(x => x.Description, description);

            UpdateResult result;
            try
            {
                result = await collection.UpdateOneAsync(filter, update, cancellationToken: ct);
            }
            catch (MongoWriteException ex) when (ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                throw new FunnelNameConflictException(
                    $"Funnel with name '{name}' already exists in the space of funnel '{funnelId}'.");
            }

            if (result.MatchedCount == 0)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
        }

        public async Task<IReadOnlyList<string>> GetNames(Guid tenantId, Guid spaceId, CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.And(
                Builders<FunnelDocument>.Filter.Eq(x => x.TenantId, tenantId),
                Builders<FunnelDocument>.Filter.Eq(x => x.SpaceId, spaceId));

            return await collection
                .Find(filter)
                .Project(x => x.Name)
                .ToListAsync(ct);
        }

        // Поиск по всей коллекции, без скоупа тенанта/спейса — для системных воронок с
        // зарезервированным именем. Если по ошибке их несколько, берётся самая старая
        // (Id — Guid v7, порядок совпадает с порядком создания). Кроется индексом по name.
        public async Task<FunnelDocument?> FindByName(string name, CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.Eq(x => x.Name, name);

            return await collection
                .Find(filter)
                .SortBy(x => x.Id)
                .FirstOrDefaultAsync(ct);
        }

        public async Task AddFlow(Guid funnelId, FlowDocument flow, CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId);
            var update = Builders<FunnelDocument>.Update.Push(x => x.Flows, flow);

            var result = await collection.UpdateOneAsync(filter, update, cancellationToken: ct);

            if (result.MatchedCount == 0)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
        }

        public async Task UpdateFlow(Guid funnelId, FlowDocument flow, CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.And(
                Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId),
                Builders<FunnelDocument>.Filter.ElemMatch(x => x.Flows, f => f.Id == flow.Id)
            );
            var update = Builders<FunnelDocument>.Update.Set(x => x.Flows.FirstMatchingElement(), flow);

            var result = await collection.UpdateOneAsync(filter, update, cancellationToken: ct);

            if (result.MatchedCount == 0)
                throw new KeyNotFoundException($"Flow with id '{flow.Id}' was not found in funnel '{funnelId}'.");
        }

        public async Task RemoveFlow(Guid funnelId, Guid flowId, CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId);
            var update = Builders<FunnelDocument>.Update.PullFilter(x => x.Flows, f => f.Id == flowId);

            var result = await collection.UpdateOneAsync(filter, update, cancellationToken: ct);

            if (result.MatchedCount == 0)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
        }

        public async Task<IReadOnlyCollection<FunnelDocument>> GetFunnels(Guid tenantId, IReadOnlyCollection<Guid> spaceIds, Guid? botId, CancellationToken ct)
        {
            // Пустой spaceIds — скоуп не ограничен, весь тенант (конвенция Lookup).
            var filters = new List<FilterDefinition<FunnelDocument>>
            {
                Builders<FunnelDocument>.Filter.Eq(x => x.TenantId, tenantId)
            };

            if (spaceIds.Count > 0)
                filters.Add(Builders<FunnelDocument>.Filter.In(x => x.SpaceId, spaceIds));

            var filter = Builders<FunnelDocument>.Filter.And(filters);

            // Новые сверху: Id — Guid v7 в Standard-представлении, байтовый порядок совпадает
            // с порядком создания. Покрывается индексом (tenantId, id desc).
            return await collection
                .Find(filter)
                .SortByDescending(x => x.Id)
                .ToListAsync(ct);
        }

        public async Task<FunnelDocument> Get(Guid funnelId)
        {
            var filter = Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId);

            var document = await collection
                .Find(filter)
                .FirstOrDefaultAsync();

            if (document is null)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");

            return document;
        }


        public async Task<IReadOnlyList<TagDocument>> AddTag(Guid funnelId, Guid tagId, CancellationToken ct)
        {
            // В воронку пишется только id (Name = null не сериализуется): имя живёт в tenant_tags.
            // Дубликаты отсекаются по id; уникальность имён обеспечивает tenant_tags.
            var tag = new TagDocument() {
                Id = tagId
            };

            var filter = Builders<FunnelDocument>.Filter.And(
                Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId),
                Builders<FunnelDocument>.Filter.Not(
                    Builders<FunnelDocument>.Filter.ElemMatch(x => x.Tags, t => t.Id == tag.Id))
            );
            var update = Builders<FunnelDocument>.Update.Push(x => x.Tags, tag);
            var options = new FindOneAndUpdateOptions<FunnelDocument, BsonDocument>
            {
                ReturnDocument = ReturnDocument.After,
                Projection = Builders<FunnelDocument>.Projection.Include(x => x.Tags)
            };

            var result = await collection.FindOneAndUpdateAsync<BsonDocument>(filter, update, options, ct);

            if (result is not null)
                return BsonSerializer.Deserialize<FunnelDocument>(result).Tags;

            var funnel = await collection
                .Find(x => x.Id == funnelId)
                .Project(x => new { x.Tags })
                .FirstOrDefaultAsync(ct);

            if (funnel is null)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
            if (funnel.Tags.Any(t => t.Id == tag.Id))
                return funnel.Tags;

            throw new InvalidOperationException($"Failed to add tag to funnel '{funnelId}'.");
        }

        public async Task<IReadOnlyList<Guid>> GetUsedTagIds(Guid tenantId, IReadOnlyCollection<Guid> spaceIds, CancellationToken ct)
        {
            // Пустой spaceIds — скоуп не ограничен, весь тенант (конвенция Lookup).
            var filters = new List<FilterDefinition<FunnelDocument>>
            {
                Builders<FunnelDocument>.Filter.Eq(x => x.TenantId, tenantId)
            };

            if (spaceIds.Count > 0)
                filters.Add(Builders<FunnelDocument>.Filter.In(x => x.SpaceId, spaceIds));

            var funnels = await collection
                .Find(Builders<FunnelDocument>.Filter.And(filters))
                .Project(x => new { x.Tags })
                .ToListAsync(ct);

            return funnels
                .SelectMany(f => (f.Tags ?? []).Select(t => t.Id))
                .Distinct()
                .ToList();
        }

        public async Task<IReadOnlyList<Guid>> GetFunnelIdsByTag(Guid tenantId, Guid tagId, CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.And(
                Builders<FunnelDocument>.Filter.Eq(x => x.TenantId, tenantId),
                Builders<FunnelDocument>.Filter.ElemMatch(x => x.Tags, t => t.Id == tagId)
            );

            return await collection.Find(filter).Project(x => x.Id).ToListAsync(ct);
        }

        public async Task<IReadOnlyList<TagDocument>> RemoveTag(Guid funnelId, Guid tagId, CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.And(
                Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId),
                Builders<FunnelDocument>.Filter.ElemMatch(x => x.Tags, t => t.Id == tagId)
            );
            var update = Builders<FunnelDocument>.Update.PullFilter(x => x.Tags, t => t.Id == tagId);
            var options = new FindOneAndUpdateOptions<FunnelDocument, BsonDocument>
            {
                ReturnDocument = ReturnDocument.After,
                Projection = Builders<FunnelDocument>.Projection.Include(x => x.Tags)
            };

            var result = await collection.FindOneAndUpdateAsync<BsonDocument>(filter, update, options, ct);

            if (result is not null)
                return BsonSerializer.Deserialize<FunnelDocument>(result).Tags;

            var exists = await collection.Find(x => x.Id == funnelId).AnyAsync(ct);
            if (!exists)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
            throw new KeyNotFoundException($"Tag with id '{tagId}' was not found in funnel '{funnelId}'.");
        }

        public async Task<IReadOnlyCollection<VariableDocument>> GetVariables(Guid funnelId, CancellationToken ct)
        {
            var funnel = await collection
                .Find(x => x.Id == funnelId)
                .Project(x => new { x.Variables })
                .FirstOrDefaultAsync(ct);

            if (funnel is null)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");

            return funnel.Variables ?? [];
        }

        public async Task<IReadOnlyList<VariableDocument>> AddVariable(Guid funnelId, VariableDocument variable, CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.And(
                Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId),
                Builders<FunnelDocument>.Filter.Not(
                    Builders<FunnelDocument>.Filter.ElemMatch(x => x.Variables, v => v.Id == variable.Id)),
                Builders<FunnelDocument>.Filter.Not(
                    Builders<FunnelDocument>.Filter.ElemMatch(x => x.Variables, v => v.Macros == variable.Macros))
            );
            var update = Builders<FunnelDocument>.Update.Push(x => x.Variables, variable);
            var options = new FindOneAndUpdateOptions<FunnelDocument, BsonDocument>
            {
                ReturnDocument = ReturnDocument.After,
                Projection = Builders<FunnelDocument>.Projection.Include(x => x.Variables)
            };

            var result = await collection.FindOneAndUpdateAsync<BsonDocument>(filter, update, options, ct);

            if (result is not null)
                return BsonSerializer.Deserialize<FunnelDocument>(result).Variables;

            var funnel = await collection
                .Find(x => x.Id == funnelId)
                .Project(x => new { x.Variables })
                .FirstOrDefaultAsync(ct);

            if (funnel is null)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
            if (funnel.Variables.Any(v => v.Id == variable.Id))
                return funnel.Variables;
            if (funnel.Variables.Any(v => v.Macros == variable.Macros))
                throw new InvalidOperationException($"Variable with macros '{variable.Macros}' already exists in funnel '{funnelId}'.");

            throw new InvalidOperationException($"Failed to add variable to funnel '{funnelId}'.");
        }

        public async Task<IReadOnlyList<VariableDocument>> RemoveVariable(Guid funnelId, Guid variableId, CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.And(
                Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId),
                Builders<FunnelDocument>.Filter.ElemMatch(x => x.Variables, v => v.Id == variableId)
            );
            var update = Builders<FunnelDocument>.Update.PullFilter(x => x.Variables, v => v.Id == variableId);
            var options = new FindOneAndUpdateOptions<FunnelDocument, BsonDocument>
            {
                ReturnDocument = ReturnDocument.After,
                Projection = Builders<FunnelDocument>.Projection.Include(x => x.Variables)
            };

            var result = await collection.FindOneAndUpdateAsync<BsonDocument>(filter, update, options, ct);

            if (result is not null)
                return BsonSerializer.Deserialize<FunnelDocument>(result).Variables;

            var exists = await collection.Find(x => x.Id == funnelId).AnyAsync(ct);
            if (!exists)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
            throw new KeyNotFoundException($"Variable with id '{variableId}' was not found in funnel '{funnelId}'.");
        }

        public async Task<IReadOnlyList<VariableDocument>> UpdateVariable(Guid funnelId, Guid variableId, string macros, string value, CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.And(
                Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId),
                Builders<FunnelDocument>.Filter.ElemMatch(x => x.Variables, v => v.Id == variableId),
                Builders<FunnelDocument>.Filter.Not(
                    Builders<FunnelDocument>.Filter.ElemMatch(x => x.Variables, v => v.Macros == macros && v.Id != variableId))
            );
            var update = Builders<FunnelDocument>.Update
                .Set(x => x.Variables.FirstMatchingElement().Macros, macros)
                .Set(x => x.Variables.FirstMatchingElement().Value, value);
            var options = new FindOneAndUpdateOptions<FunnelDocument, BsonDocument>
            {
                ReturnDocument = ReturnDocument.After,
                Projection = Builders<FunnelDocument>.Projection.Include(x => x.Variables)
            };

            var result = await collection.FindOneAndUpdateAsync<BsonDocument>(filter, update, options, ct);

            if (result is not null)
                return BsonSerializer.Deserialize<FunnelDocument>(result).Variables;

            var funnel = await collection
                .Find(x => x.Id == funnelId)
                .Project(x => new { x.Variables })
                .FirstOrDefaultAsync(ct);

            if (funnel is null)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
            if (funnel.Variables.All(v => v.Id != variableId))
                throw new KeyNotFoundException($"Variable with id '{variableId}' was not found in funnel '{funnelId}'.");
            if (funnel.Variables.Any(v => v.Macros == macros && v.Id != variableId))
                throw new InvalidOperationException($"Variable with macros '{macros}' already exists in funnel '{funnelId}'.");

            return funnel.Variables;
        }

        public async Task<IReadOnlyCollection<FunnelDocument>> GetAllActive(CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.Eq(x => x.IsActive, true);
            return await collection.Find(filter).ToListAsync(ct);
        }

        public async Task SetIsActiveState(Guid funnelId, bool isActive, CancellationToken ct)
        {
            var filter = Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId);
            var update = Builders<FunnelDocument>.Update.Set(x => x.IsActive, isActive);

            var result = await collection.UpdateOneAsync(filter, update, cancellationToken: ct);

            if (result.MatchedCount == 0)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
        }

        public async Task SetIsTranslatorOn(Guid funnelId, bool? isInputTranslatorOn, bool? isOutputTranslatorOn, CancellationToken ct)
        {
            if (isInputTranslatorOn is null && isOutputTranslatorOn is null)
                return;

            var filter = Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId);

            var updates = new List<UpdateDefinition<FunnelDocument>>();
            if (isInputTranslatorOn.HasValue)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.IsInputTranslatorOn, isInputTranslatorOn.Value));
            if (isOutputTranslatorOn.HasValue)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.IsOutputTranslatorOn, isOutputTranslatorOn.Value));

            var update = Builders<FunnelDocument>.Update.Combine(updates);

            var result = await collection.UpdateOneAsync(filter, update, cancellationToken: ct);

            if (result.MatchedCount == 0)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
        }

        public async Task SetRecognition(Guid funnelId, RecognitionType? photoRecognition, RecognitionType? videoRecognition, RecognitionType? voiceRecognition, CancellationToken ct)
        {
            if (photoRecognition is null && videoRecognition is null && voiceRecognition is null)
                return;

            var filter = Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId);

            var updates = new List<UpdateDefinition<FunnelDocument>>();
            if (photoRecognition.HasValue)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.PhotoRecognition, photoRecognition.Value));
            if (videoRecognition.HasValue)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.VideoRecognition, videoRecognition.Value));
            if (voiceRecognition.HasValue)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.VoiceRecognition, voiceRecognition.Value));

            var update = Builders<FunnelDocument>.Update.Combine(updates);

            var result = await collection.UpdateOneAsync(filter, update, cancellationToken: ct);

            if (result.MatchedCount == 0)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
        }

        public async Task SetDelays(Guid funnelId, int? readDelay, int? replyDelay, CancellationToken ct)
        {
            if (readDelay is null && replyDelay is null)
                return;

            var filter = Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId);

            var updates = new List<UpdateDefinition<FunnelDocument>>();
            if (readDelay.HasValue)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.ReadDelay, readDelay.Value));
            if (replyDelay.HasValue)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.ReplyDelay, replyDelay.Value));

            var update = Builders<FunnelDocument>.Update.Combine(updates);

            var result = await collection.UpdateOneAsync(filter, update, cancellationToken: ct);

            if (result.MatchedCount == 0)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
        }

        public async Task SetAiModels(Guid funnelId, Guid? aiRouterModelPresetId, Guid? aiReplyModelPresetId, double? aiReplyTemperature, CancellationToken ct)
        {
            if (aiRouterModelPresetId is null && aiReplyModelPresetId is null && aiReplyTemperature is null)
                return;

            var filter = Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId);

            var updates = new List<UpdateDefinition<FunnelDocument>>();
            if (aiRouterModelPresetId.HasValue)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.AiRouterModelPresetId, aiRouterModelPresetId.Value));
            if (aiReplyModelPresetId.HasValue)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.AiReplyModelPresetId, aiReplyModelPresetId.Value));
            if (aiReplyTemperature.HasValue)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.AiReplyTemperature, aiReplyTemperature.Value));

            var update = Builders<FunnelDocument>.Update.Combine(updates);

            var result = await collection.UpdateOneAsync(filter, update, cancellationToken: ct);

            if (result.MatchedCount == 0)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
        }

        public async Task SetAiPrompts(Guid funnelId, string? globalLegend, string? restrictions, string? responseStyle, CancellationToken ct)
        {
            if (globalLegend is null && restrictions is null && responseStyle is null)
                return;

            var filter = Builders<FunnelDocument>.Filter.Eq(x => x.Id, funnelId);

            var updates = new List<UpdateDefinition<FunnelDocument>>();
            if (globalLegend is not null)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.GlobalLegend, globalLegend));
            if (restrictions is not null)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.Restrictions, restrictions));
            if (responseStyle is not null)
                updates.Add(Builders<FunnelDocument>.Update.Set(x => x.ResponseStyle, responseStyle));

            var update = Builders<FunnelDocument>.Update.Combine(updates);

            var result = await collection.UpdateOneAsync(filter, update, cancellationToken: ct);

            if (result.MatchedCount == 0)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");
        }

        #endregion
    }
}
