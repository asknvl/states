using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using states.Dtos.Edges;
using states.Dtos.Edges.Conditions;
using states.Dtos.LeadEvents;
using states.Dtos.MassActions;
using states.Dtos.Nodes;

namespace states.Swagger
{
    /// <summary>
    /// Объявляет в схеме каждого подтипа [JsonPolymorphic]-иерархии свойство-дискриминатор
    /// (edgeType/nodeType/type/eventType) с его единственным значением и помечает обязательным.
    /// STJ пишет дискриминатор синтетически, CLR-свойства нет — без фильтра поле видно только
    /// в discriminator.mapping oneOf-обёртки и в примерах, и по схеме подтипа нельзя собрать
    /// контракт. Имя и значение берутся из тех же STJ-атрибутов, что использует рантайм.
    /// </summary>
    public class DiscriminatorSchemaFilter : ISchemaFilter
    {
        // Только базы, отдаваемые в контрактах полиморфно. Иерархии вне списка (NodeAction)
        // используются конкретными типами, дискриминатор в их JSON не пишется — не трогаем.
        private static readonly HashSet<Type> polymorphicBases =
        [
            typeof(Edge),
            typeof(NodeData),
            typeof(LeadCondition),
            typeof(LeadEventBaseDto),
            typeof(MassActionMove)
        ];

        public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
        {
            var baseType = context.Type.BaseType;
            while (baseType is not null && !polymorphicBases.Contains(baseType))
                baseType = baseType.BaseType;

            if (baseType is null)
                return;

            var propName = baseType.GetCustomAttribute<JsonPolymorphicAttribute>()?.TypeDiscriminatorPropertyName;
            var value = baseType.GetCustomAttributes<JsonDerivedTypeAttribute>()
                .FirstOrDefault(a => a.DerivedType == context.Type)?
                .TypeDiscriminator as string;

            if (propName is null || value is null)
                return;

            if (schema is not OpenApiSchema concrete)
                return;

            var discriminatorProperty = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = new List<JsonNode> { JsonValue.Create(value)! }
            };

            // Дискриминатор — первым свойством: STJ ожидает его в начале объекта,
            // в таком же порядке его показывают и примеры.
            var properties = new Dictionary<string, IOpenApiSchema> { [propName] = discriminatorProperty };
            if (concrete.Properties is not null)
                foreach (var property in concrete.Properties)
                    if (property.Key != propName)
                        properties[property.Key] = property.Value;

            concrete.Properties = properties;

            concrete.Required ??= new HashSet<string>();
            concrete.Required.Add(propName);
        }
    }
}
