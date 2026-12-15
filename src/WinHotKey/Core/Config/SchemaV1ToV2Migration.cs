using System.Text.Json.Nodes;

namespace WinHotKey.Core.Config;

/// <summary>
/// v1 -> v2 무손실 스키마 마이그레이션.
/// 기존 항목·설정·미지원 필드(Extra)를 100% 보존하면서 schemaVersion=2, minAppVersion="1.3.0"을 기록합니다.
/// </summary>
public sealed class SchemaV1ToV2Migration : IConfigMigration
{
    public int FromVersion => 1;

    public JsonNode Migrate(JsonNode root)
    {
        if (root is not JsonObject obj)
            return root;

        obj["schemaVersion"] = AppConfig.CurrentSchemaVersion;
        obj["minAppVersion"] = AppConfig.CurrentMinAppVersion;
        return obj;
    }
}
