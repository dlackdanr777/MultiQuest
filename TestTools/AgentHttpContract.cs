using System.Net;
using System.Text.Json;

namespace MultiQuest.TestTools;

public sealed class ContractValidationResult
{
    public bool IsValid => Errors.Count == 0;
    public List<string> Errors { get; } = [];
}

public static class AgentHttpContract
{
    public const int ApiVersion = 7;

    private static readonly IReadOnlyDictionary<string, JsonValueKind[]>
        StatusFields = new Dictionary<string, JsonValueKind[]>
        {
            ["ok"] = [JsonValueKind.True, JsonValueKind.False],
            ["apiVersion"] = [JsonValueKind.Number],
            ["deviceName"] = [JsonValueKind.String],
            ["deviceNameSource"] = [JsonValueKind.String],
            ["deviceId"] = [JsonValueKind.String],
            ["deviceIdAvailable"] = [JsonValueKind.True, JsonValueKind.False],
            ["deviceIdState"] = [JsonValueKind.String],
            ["model"] = [JsonValueKind.String],
            ["serial"] = [JsonValueKind.String],
            ["ip"] = [JsonValueKind.String],
            ["statusPort"] = [JsonValueKind.Number],
            ["rtspPort"] = [JsonValueKind.Number],
            ["rtspUrl"] = [JsonValueKind.String],
            ["battery"] = [JsonValueKind.Number],
            ["isCharging"] = [JsonValueKind.True, JsonValueKind.False],
            ["chargingStatus"] = [JsonValueKind.String],
            ["interactive"] = [JsonValueKind.True, JsonValueKind.False],
            ["deviceIdle"] = [JsonValueKind.True, JsonValueKind.False],
            ["agentVersion"] = [JsonValueKind.String],
            ["streamState"] = [JsonValueKind.String],
            ["streamGeneration"] = [JsonValueKind.Number],
            ["encodedFrameCount"] = [JsonValueKind.Number],
            ["lastFrameAtMs"] = [JsonValueKind.Number],
            ["frameAgeMs"] = [JsonValueKind.Number],
            ["rtspClientCount"] = [JsonValueKind.Number],
            ["streamWidth"] = [JsonValueKind.Number],
            ["streamHeight"] = [JsonValueKind.Number],
            ["streamFps"] = [JsonValueKind.Number],
            ["streamBitrate"] = [JsonValueKind.Number],
            ["captureServiceAlive"] = [JsonValueKind.True, JsonValueKind.False],
            ["captureCleanupInProgress"] = [JsonValueKind.True, JsonValueKind.False],
            ["activeCaptureOperationId"] = [JsonValueKind.String],
            ["lastCaptureError"] = [JsonValueKind.String],
            ["timestamp"] = [JsonValueKind.Number]
        };

    public static ContractValidationResult ValidateStatus(string json)
    {
        var result = new ContractValidationResult();
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                result.Errors.Add("status 응답 루트가 JSON object가 아닙니다.");
                return result;
            }

            foreach ((string field, JsonValueKind[] kinds) in StatusFields)
            {
                if (!document.RootElement.TryGetProperty(field, out JsonElement value))
                {
                    result.Errors.Add($"필수 필드 누락: {field}");
                    continue;
                }

                if (!kinds.Contains(value.ValueKind))
                    result.Errors.Add($"필드 자료형 오류: {field}={value.ValueKind}");
            }

            if (document.RootElement.TryGetProperty("apiVersion", out JsonElement api) &&
                api.TryGetInt32(out int version) &&
                version != ApiVersion)
            {
                result.Errors.Add($"apiVersion 불일치: {version}, expected={ApiVersion}");
            }

            if (document.RootElement.TryGetProperty("deviceId", out JsonElement id) &&
                id.ValueKind == JsonValueKind.String &&
                !IsTestOrQuestDeviceId(id.GetString()))
            {
                result.Errors.Add("deviceId가 유효한 Quest/테스트 형식이 아닙니다.");
            }
        }
        catch (JsonException ex)
        {
            result.Errors.Add($"JSON 파싱 실패: {ex.Message}");
        }

        return result;
    }

    public static bool IsTestOrQuestDeviceId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;
        string normalized = value.Trim();
        return normalized.Length == 16 &&
            normalized.All(Uri.IsHexDigit) &&
            !normalized.All(character => character == '0') &&
            !string.Equals(
                normalized,
                "B2097CDCF576C50C",
                StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<ContractProbeResult> ProbeAsync(
        HttpClient client,
        string host,
        int port,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        using HttpResponseMessage statusResponse = await client.GetAsync(
            $"http://{host}:{port}/status",
            cancellationToken);
        string statusJson = await statusResponse.Content.ReadAsStringAsync(
            cancellationToken);
        stopwatch.Stop();

        ContractValidationResult contract = ValidateStatus(statusJson);
        return new ContractProbeResult
        {
            StatusCode = (int)statusResponse.StatusCode,
            ElapsedMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            Contract = contract,
            StatusJson = statusJson
        };
    }
}

public sealed class ContractProbeResult
{
    public int StatusCode { get; init; }
    public double ElapsedMilliseconds { get; init; }
    public ContractValidationResult Contract { get; init; } = new();
    public string StatusJson { get; init; } = string.Empty;
}
