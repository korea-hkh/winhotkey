using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace WinHotKey.Core.Config;

public interface IConfigMigration
{
    int FromVersion { get; }
    JsonNode Migrate(JsonNode root);
}

[JsonSerializable(typeof(AppConfig))]
internal partial class AppJsonSerializerContext : JsonSerializerContext
{
}

public sealed record ConfigDeserializeResult(
    AppConfig Config,
    bool IsNewerUnsupportedSchema,
    bool WasMigrated);

public static class ConfigSerializer
{
    private static readonly AppJsonSerializerContext SerializerContext = CreateContext();

    private static AppJsonSerializerContext CreateContext()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        };
        return new AppJsonSerializerContext(options);
    }

    public static byte[] SerializeToUtf8Bytes(AppConfig config)
    {
        return JsonSerializer.SerializeToUtf8Bytes(config, SerializerContext.AppConfig);
    }

    public static string SerializeToString(AppConfig config)
    {
        return JsonSerializer.Serialize(config, SerializerContext.AppConfig);
    }

    public static ConfigDeserializeResult Deserialize(
        string json,
        IEnumerable<IConfigMigration>? migrations = null)
    {
        var rootNode = JsonNode.Parse(json)
            ?? throw new JsonException("설정 JSON 루트가 비어 있습니다.");

        if (rootNode is not JsonObject rootObj)
            throw new JsonException("설정 JSON 루트는 객체여야 합니다.");

        var schemaVersion = 0;
        if (rootObj.TryGetPropertyValue("schemaVersion", out var verNode) && verNode is not null)
        {
            schemaVersion = verNode.GetValue<int>();
        }
        else
        {
            throw new JsonException("schemaVersion 필드가 누락되었습니다.");
        }

        if (schemaVersion <= 0)
            throw new JsonException($"유효하지 않은 schemaVersion입니다: {schemaVersion}");

        var isNewer = schemaVersion > AppConfig.CurrentSchemaVersion;
        var wasMigrated = false;

        if (!isNewer && schemaVersion < AppConfig.CurrentSchemaVersion && migrations is not null)
        {
            var migrationMap = migrations.ToDictionary(m => m.FromVersion);
            var currentNode = (JsonNode)rootObj;
            var v = schemaVersion;
            while (v < AppConfig.CurrentSchemaVersion && migrationMap.TryGetValue(v, out var migration))
            {
                currentNode = migration.Migrate(currentNode);
                v++;
                wasMigrated = true;
            }
            rootNode = currentNode;
        }

        var config = rootNode.Deserialize(SerializerContext.AppConfig)
            ?? throw new JsonException("AppConfig 역직렬화 결과가 null입니다.");

        config.Settings ??= new AppSettings();
        config.Items ??= [];

        // 중복 또는 빈 GUID 방지 + v1.0 초기 빌드에서 오염된 계산 속성 키 자동 정리
        string[] legacyComputedKeys =
        [
            "isFolderType", "isAppType", "isUrlType", "isClickType", "isSupportedType",
            "isSupportedFolderType", "isAppsFolderTarget",
        ];

        var seenIds = new HashSet<Guid>();
        foreach (var item in config.Items)
        {
            if (item.Id == Guid.Empty || !seenIds.Add(item.Id))
                item.Id = Guid.NewGuid();
            item.Name ??= string.Empty;
            item.Type ??= "folder";
            item.TargetPath ??= string.Empty;

            if (item.Extra is not null)
            {
                foreach (var key in legacyComputedKeys)
                    item.Extra.Remove(key);
                if (item.Extra.Count == 0)
                    item.Extra = null;
            }
        }

        return new ConfigDeserializeResult(config, isNewer, wasMigrated);
    }
}
