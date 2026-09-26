using MongoDB.Bson.Serialization.Attributes;

namespace states.Mongo.Documents.Folders
{
    public class FolderDocument
    {
        [BsonId]
        [BsonElement("id")]
        public Guid Id { get; set; }

        [BsonElement("tenantId")]
        public Guid TenantId { get; set; }

        [BsonElement("spaceId")]
        public Guid SpaceId { get; set; }

        [BsonElement("funnelId")]
        public Guid FunnelId { get; set; }

        [BsonElement("name")]
        public string Name { get; set; }

        [BsonElement("order")]
        public int Order { get; set; }
        
        [BsonElement("isHidden")]
        public bool IsHidden {get; set;}

        // Папка-источник, из которой эта папка скопирована (импорт операторских шаблонов,
        // копия воронки). Unique-partial индекс (tenantId, funnelId, sourceFolderId)
        // не даёт импортировать одну папку в воронку дважды; у созданных руками папок
        // поля нет вовсе — они под индекс не попадают.
        [BsonElement("sourceFolderId")]
        [BsonIgnoreIfNull]
        public Guid? SourceFolderId { get; set; }

        [BsonElement("createdAt")]
        public DateTime CreatedAt { get; set; }
    }
}
