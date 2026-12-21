using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MultiQuest_Management;

public sealed class AgentRegistrationHistoryEntry
{
    public string HistoryId { get; set; } = Guid.NewGuid().ToString("N");
    public string DeviceId { get; set; } = string.Empty;
    public string? PreviousUserId { get; set; }
    public string? NewUserId { get; set; }
    public string? LastGoodUserId { get; set; }
    public DateTime ChangedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string Actor { get; set; } = string.Empty;
    public bool AutomaticRestore { get; set; }
    public bool AgentApplied { get; set; }
    public bool ExplicitClear { get; set; }
    public long AgentRevision { get; set; }
}

public sealed class AgentRegistrationRecord
{
    public string DeviceId { get; set; } = string.Empty;
    public string? UserId { get; set; }
    public string? LastGoodUserId { get; set; }
    public string? TrustedSerial { get; set; }
    public string? LastKnownIp { get; set; }
    public DateTime? LastSeenUtc { get; set; }
    public bool NameExplicitlyCleared { get; set; }
    public long LastAgentRevision { get; set; }
    public long LastLocalSequence { get; set; }
    public List<AgentRegistrationHistoryEntry> History { get; set; } = new();
}

public sealed class AgentRegistrationDocument
{
    public int FormatVersion { get; set; } = 2;
    public DateTime SavedAtUtc { get; set; }
    public List<AgentRegistrationRecord> Registrations { get; set; } = new();
    public Dictionary<string, string> UntrustedLegacyAliases { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

public sealed class AgentRegistrationImportPreview
{
    public int NewRegistrations { get; set; }
    public int ExistingMatches { get; set; }
    public int NameConflicts { get; set; }
    public int DeviceIdConflicts { get; set; }
    public int InvalidEntries { get; set; }
    public int IncomingHistoryEntries { get; set; }
}

public sealed class PendingAgentNameChange
{
    public string ExpectedName { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public string Actor { get; init; } = "Administrator";
    public bool AutomaticRestore { get; init; }
    public DateTime RequestedAtUtc { get; init; }
}

public sealed class AgentNameRecoveryStore
{
    public const int CurrentFormatVersion = 2;
    public const long MaximumImportBytes = 4_000_000;

    private readonly object _lock = new();
    private readonly string _directory;
    private readonly string _filePath;
    private readonly string _legacyFilePath;
    private readonly JsonSerializerOptions _jsonOptions =
        new() { PropertyNameCaseInsensitive = true, WriteIndented = true };
    private readonly Dictionary<
        string,
        AgentRegistrationRecord> _records =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<
        string,
        PendingAgentNameChange> _pendingNames =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _legacyAliases =
        new(StringComparer.OrdinalIgnoreCase);

    private Task? _saveTask;
    private bool _saveRequested;
    private Exception? _lastSaveError;

    private AgentNameRecoveryStore(
        string directory,
        AgentRegistrationDocument? document)
    {
        _directory = directory;
        _filePath = Path.Combine(directory, "agent-registry-v2.json");
        _legacyFilePath = Path.Combine(
            directory,
            "agent-name-cache.json");

        if (document == null)
            return;

        foreach (AgentRegistrationRecord record in
                 document.Registrations.Where(IsPersistableRecord))
        {
            NormalizeRecord(record);
            _records[record.DeviceId] = record;
        }

        if (document.UntrustedLegacyAliases != null)
        {
            foreach (var alias in document.UntrustedLegacyAliases)
            {
                if (!string.IsNullOrWhiteSpace(alias.Key) &&
                    !string.IsNullOrWhiteSpace(alias.Value))
                {
                    _legacyAliases[alias.Key] = alias.Value;
                }
            }
        }
    }

    public string RegistryFilePath => _filePath;
    public string BackupDirectory => Path.Combine(_directory, "Backups");
    public Exception? LastSaveError
    {
        get
        {
            lock (_lock)
                return _lastSaveError;
        }
    }

    public static AgentNameRecoveryStore Load()
    {
        string directory = IntegrationTestRuntime.IsEnabled
            ? Path.Combine(IntegrationTestRuntime.DataRoot, "AgentRegistry")
            : Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "MultiQuest Management");

        return Load(directory);
    }

    public static AgentNameRecoveryStore Load(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory.CreateDirectory(directory);

        var store = new AgentNameRecoveryStore(directory, null);
        AgentRegistrationDocument? document = store.LoadBestDocument();

        if (document != null)
        {
            foreach (AgentRegistrationRecord record in
                     document.Registrations.Where(IsPersistableRecord))
            {
                NormalizeRecord(record);
                store._records[record.DeviceId] = record;
            }

            if (document.UntrustedLegacyAliases != null)
            {
                foreach (var alias in document.UntrustedLegacyAliases)
                {
                    if (!string.IsNullOrWhiteSpace(alias.Key) &&
                        !string.IsNullOrWhiteSpace(alias.Value))
                    {
                        store._legacyAliases[alias.Key] = alias.Value;
                    }
                }
            }

            return store;
        }

        store.ImportLegacyCache();
        return store;
    }

    public AgentRegistrationRecord? Find(string? deviceId)
    {
        if (!AgentIdentity.IsValidDeviceId(deviceId))
            return null;

        lock (_lock)
            return _records.TryGetValue(
                deviceId!.Trim(),
                out AgentRegistrationRecord? record)
                ? CloneRecord(record)
                : null;
    }

    public bool TryGet(
        IEnumerable<string> keys,
        out string name)
    {
        name = string.Empty;
        if (keys == null)
            return false;

        lock (_lock)
        {
            foreach (string rawKey in keys)
            {
                string key = rawKey?.Trim() ?? string.Empty;
                if (key.StartsWith(
                        "id:",
                        StringComparison.OrdinalIgnoreCase))
                {
                    string id = key[3..];
                    if (_records.TryGetValue(
                            id,
                            out AgentRegistrationRecord? record) &&
                        !string.IsNullOrWhiteSpace(
                            record.LastGoodUserId))
                    {
                        name = record.LastGoodUserId!;
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public void Put(
        IEnumerable<string> keys,
        string name)
    {
        string? deviceId = keys?
            .FirstOrDefault(key =>
                key?.StartsWith(
                    "id:",
                    StringComparison.OrdinalIgnoreCase) == true)?
            .Substring(3);

        ObserveAgentName(
            deviceId,
            name,
            agentRevision: 0,
            explicitlyCleared: false,
            serial: null,
            host: null,
            reason: "LEGACY_CACHE_OBSERVATION",
            actor: "Legacy Administrator Cache");
    }

    public AgentRegistrationRecord ObserveAgentName(
        string? deviceId,
        string? observedName,
        long agentRevision,
        bool explicitlyCleared,
        string? serial,
        string? host,
        string reason,
        string actor)
    {
        if (!AgentIdentity.IsValidDeviceId(deviceId))
            throw new ArgumentException(
                "Valid DeviceId is required.",
                nameof(deviceId));

        string id = deviceId!.Trim();
        string? normalizedName = NormalizeUserId(observedName);

        lock (_lock)
        {
            AgentRegistrationRecord record = GetOrCreateLocked(id);
            UpdateTrustedSerialLocked(record, serial);
            UpdateHostLocked(record, host);

            if (agentRevision > 0 &&
                agentRevision < record.LastAgentRevision)
            {
                return CloneRecord(record);
            }

            if (record.LastAgentRevision > 0 &&
                agentRevision == 0 &&
                (!(_pendingNames.TryGetValue(
                         id,
                         out PendingAgentNameChange? modernPending) &&
                    modernPending != null &&
                    DateTime.UtcNow -
                        modernPending.RequestedAtUtc <=
                        TimeSpan.FromMinutes(1) &&
                    string.Equals(
                        modernPending.ExpectedName,
                        normalizedName,
                        StringComparison.Ordinal))))
            {
                return CloneRecord(record);
            }

            if (agentRevision > record.LastAgentRevision)
                record.LastAgentRevision = agentRevision;

            if (explicitlyCleared)
            {
                bool changedClear =
                    !record.NameExplicitlyCleared;

                record.NameExplicitlyCleared =
                    explicitlyCleared;
                record.UserId = string.Empty;

                if (changedClear)
                {
                    AddHistoryLocked(
                        record,
                        previous: record.LastGoodUserId,
                        next: string.Empty,
                        reason: explicitlyCleared
                            ? "EXPLICIT_CLEAR"
                            : reason,
                        actor: actor,
                        automaticRestore: false,
                        agentApplied: true,
                        explicitClear: explicitlyCleared,
                        agentRevision);
                    QueueSaveLocked();
                }

                return CloneRecord(record);
            }

            bool generated = AgentIdentity.IsGeneratedName(
                normalizedName,
                record.DeviceId,
                host,
                null);
            if (normalizedName == null ||
                normalizedName == string.Empty ||
                generated)
            {
                if (record.UserId != null)
                {
                    record.UserId = null;
                    QueueSaveLocked();
                }

                return CloneRecord(record);
            }

            string previous = record.UserId ?? string.Empty;
            if (string.Equals(
                    previous,
                    normalizedName,
                    StringComparison.Ordinal))
            {
                record.UserId = normalizedName;
                record.LastGoodUserId = normalizedName;
                record.NameExplicitlyCleared = false;
                return CloneRecord(record);
            }

            PendingAgentNameChange? matchedPending = null;
            if (_pendingNames.TryGetValue(
                    id,
                    out PendingAgentNameChange? pending) &&
                pending != null)
            {
                if (DateTime.UtcNow - pending.RequestedAtUtc >
                    TimeSpan.FromMinutes(1) ||
                    !string.Equals(
                        pending.ExpectedName,
                        normalizedName,
                        StringComparison.Ordinal))
                {
                    _pendingNames.Remove(id);
                }
                else
                {
                    matchedPending = pending;
                    reason = pending.Reason;
                    actor = pending.Actor;
                    _pendingNames.Remove(id);
                }
            }

            record.LastLocalSequence++;
            record.UserId = normalizedName;
            record.LastGoodUserId = normalizedName;
            record.NameExplicitlyCleared = false;

            AddHistoryLocked(
                record,
                previous,
                normalizedName,
                reason,
                actor,
                automaticRestore:
                    matchedPending?.AutomaticRestore == true ||
                    reason.Contains(
                        "AUTO",
                        StringComparison.OrdinalIgnoreCase),
                agentApplied: true,
                explicitClear: false,
                agentRevision);
            QueueSaveLocked();
            return CloneRecord(record);
        }
    }

    public void ObserveExplicitClear(
        string deviceId,
        long agentRevision = 0)
    {
        ObserveAgentName(
            deviceId,
            string.Empty,
            agentRevision,
            explicitlyCleared: true,
            serial: null,
            host: null,
            reason: "EXPLICIT_CLEAR",
            actor: "Agent");
    }

    public void ObserveConnection(
        string? deviceId,
        string? serial,
        string? host,
        DateTime observedAtUtc)
    {
        if (!AgentIdentity.IsValidDeviceId(deviceId))
            return;

        lock (_lock)
        {
            AgentRegistrationRecord record =
                GetOrCreateLocked(deviceId!.Trim());
            bool changed =
                UpdateTrustedSerialLocked(record, serial) |
                UpdateHostLocked(record, host);

            if (!record.LastSeenUtc.HasValue ||
                observedAtUtc - record.LastSeenUtc.Value >=
                    TimeSpan.FromMinutes(5))
            {
                record.LastSeenUtc = observedAtUtc;
                changed = true;
            }

            if (changed)
                QueueSaveLocked();
        }
    }

    public void BeginPendingNameChange(
        string deviceId,
        string expectedName,
        string reason,
        string actor,
        bool automaticRestore)
    {
        if (!AgentIdentity.IsValidDeviceId(deviceId) ||
            string.IsNullOrWhiteSpace(expectedName))
        {
            throw new ArgumentException(
                "Valid DeviceId and user ID are required.");
        }

        lock (_lock)
        {
            _pendingNames[deviceId.Trim()] =
                new PendingAgentNameChange
                {
                    ExpectedName = expectedName.Trim(),
                    Reason = reason,
                    Actor = actor,
                    AutomaticRestore = automaticRestore,
                    RequestedAtUtc = DateTime.UtcNow
                };
        }
    }

    public bool TryGetAutoRestoreName(
        string? deviceId,
        bool currentExplicitlyCleared,
        out string name)
    {
        name = string.Empty;
        if (!AgentIdentity.IsValidDeviceId(deviceId) ||
            currentExplicitlyCleared)
        {
            return false;
        }

        lock (_lock)
        {
            if (!_records.TryGetValue(
                    deviceId!.Trim(),
                    out AgentRegistrationRecord? record) ||
                record.NameExplicitlyCleared ||
                string.IsNullOrWhiteSpace(record.LastGoodUserId) ||
                AgentIdentity.IsGeneratedName(
                    record.LastGoodUserId,
                    record.DeviceId,
                    record.LastKnownIp,
                    null))
            {
                return false;
            }

            name = record.LastGoodUserId;
            return true;
        }
    }

    public IReadOnlyList<AgentRegistrationHistoryEntry>
        GetHistory(string? deviceId)
    {
        if (!AgentIdentity.IsValidDeviceId(deviceId))
            return Array.Empty<AgentRegistrationHistoryEntry>();

        lock (_lock)
        {
            return _records.TryGetValue(
                deviceId!.Trim(),
                out AgentRegistrationRecord? record)
                ? record.History
                    .OrderByDescending(x => x.ChangedAtUtc)
                    .Select(CloneHistory)
                    .ToArray()
                : Array.Empty<AgentRegistrationHistoryEntry>();
        }
    }

    public AgentRegistrationDocument ExportDocument()
    {
        lock (_lock)
            return CreateSnapshotLocked();
    }

    public async Task ExportAsync(string destinationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        AgentRegistrationDocument document = ExportDocument();
        await WriteJsonAtomicallyAsync(
                destinationPath,
                document,
                createBackup: false)
            .ConfigureAwait(false);
    }

    public async Task<AgentRegistrationImportPreview> PreviewImportAsync(
        string sourcePath)
    {
        AgentRegistrationDocument document =
            await ReadImportDocumentAsync(sourcePath)
                .ConfigureAwait(false);

        var preview = new AgentRegistrationImportPreview();
        var incomingIds = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);

        lock (_lock)
        {
            foreach (AgentRegistrationRecord incoming in
                     document.Registrations)
            {
                if (!IsPersistableRecord(incoming))
                {
                    preview.InvalidEntries++;
                    continue;
                }

                if (!incomingIds.Add(
                        incoming.DeviceId.Trim()))
                {
                    preview.DeviceIdConflicts++;
                    preview.InvalidEntries++;
                    continue;
                }

                preview.IncomingHistoryEntries +=
                    incoming.History?.Count ?? 0;

                if (!_records.TryGetValue(
                        incoming.DeviceId.Trim(),
                        out AgentRegistrationRecord? existing))
                {
                    preview.NewRegistrations++;
                    continue;
                }

                if (RecordsEqual(existing, incoming))
                {
                    preview.ExistingMatches++;
                }
                else
                {
                    preview.NameConflicts++;
                }
            }
        }

        return preview;
    }

    public async Task<AgentRegistrationImportPreview> ImportAsync(
        string sourcePath)
    {
        AgentRegistrationDocument document =
            await ReadImportDocumentAsync(sourcePath)
                .ConfigureAwait(false);
        AgentRegistrationImportPreview preview =
            await PreviewImportAsync(sourcePath)
                .ConfigureAwait(false);

        var importedIds = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);
        lock (_lock)
        {
            foreach (AgentRegistrationRecord incoming in
                     document.Registrations)
            {
                if (!IsPersistableRecord(incoming) ||
                    !importedIds.Add(incoming.DeviceId.Trim()))
                {
                    continue;
                }

                if (_records.TryGetValue(
                        incoming.DeviceId.Trim(),
                        out AgentRegistrationRecord? existing))
                {
                    if (RecordsEqual(existing, incoming))
                    {
                        MergeMissingHistory(existing, incoming);
                    }

                    continue;
                }

                NormalizeRecord(incoming);
                _records[incoming.DeviceId] = CloneRecord(incoming);
            }

            QueueSaveLocked();
        }

        await FlushAsync().ConfigureAwait(false);
        return preview;
    }

    public string[] GetBackups()
    {
        string backupDirectory = BackupDirectory;
        if (!Directory.Exists(backupDirectory))
            return Array.Empty<string>();

        return Directory
            .GetFiles(
                backupDirectory,
                "agent-registry-v2-*.json")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToArray();
    }

    public async Task RestoreLatestBackupAsync()
    {
        string backup = GetBackups().FirstOrDefault() ??
            throw new FileNotFoundException(
                "복원 가능한 등록 백업이 없습니다.");

        AgentRegistrationDocument document =
            await ReadImportDocumentAsync(backup)
                .ConfigureAwait(false);

        lock (_lock)
        {
            _records.Clear();
            foreach (AgentRegistrationRecord record in
                     document.Registrations.Where(IsPersistableRecord))
            {
                NormalizeRecord(record);
                _records[record.DeviceId] = CloneRecord(record);
            }

            QueueSaveLocked();
        }

        await FlushAsync().ConfigureAwait(false);
    }

    public async Task FlushAsync()
    {
        Task? saveTask;
        lock (_lock)
        {
            if (_saveTask == null && !_saveRequested)
            {
                Exception? error = _lastSaveError;
                if (error != null)
                    throw new IOException(
                        "등록 데이터 저장에 실패했습니다.",
                        error);
                return;
            }

            saveTask = _saveTask;
        }

        if (saveTask != null)
            await saveTask.ConfigureAwait(false);

        lock (_lock)
        {
            if (_lastSaveError != null)
                throw new IOException(
                    "등록 데이터 저장에 실패했습니다.",
                    _lastSaveError);
        }
    }

    private AgentRegistrationDocument? LoadBestDocument()
    {
        if (TryReadDocument(_filePath, out var current))
            return current;

        foreach (string backup in GetBackups())
        {
            if (TryReadDocument(backup, out var restored))
                return restored;
        }

        return null;
    }

    private bool TryReadDocument(
        string path,
        out AgentRegistrationDocument? document)
    {
        document = null;
        if (!File.Exists(path))
            return false;

        try
        {
            string json = File.ReadAllText(path);
            document = JsonSerializer.Deserialize<
                AgentRegistrationDocument>(json, _jsonOptions);
            if (document == null ||
                document.FormatVersion > CurrentFormatVersion ||
                document.Registrations == null)
            {
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(
                $"[AgentRegistry] load failed: " +
                $"{path}: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private void ImportLegacyCache()
    {
        if (!File.Exists(_legacyFilePath))
            return;

        try
        {
            string json = File.ReadAllText(_legacyFilePath);
            var legacy =
                JsonSerializer.Deserialize<
                    Dictionary<string, string>>(
                    json,
                    _jsonOptions);

            if (legacy == null)
                return;

            foreach (var item in legacy)
            {
                string key = item.Key?.Trim() ?? string.Empty;
                string value = item.Value?.Trim() ?? string.Empty;
                if (key.StartsWith(
                        "id:",
                        StringComparison.OrdinalIgnoreCase))
                {
                    string id = key[3..];
                    if (!AgentIdentity.IsValidDeviceId(id))
                        continue;

                    AgentRegistrationRecord record =
                        GetOrCreateLocked(id);
                    if (!AgentIdentity.IsGeneratedName(
                            value,
                            id))
                    {
                        record.UserId = value;
                        record.LastGoodUserId = value;
                        record.NameExplicitlyCleared = false;
                        AddHistoryLocked(
                            record,
                            previous: string.Empty,
                            next: value,
                            reason: "LEGACY_CACHE_MIGRATION",
                            actor: "Migration",
                            automaticRestore: false,
                            agentApplied: true,
                            explicitClear: false,
                            agentRevision: 0);
                    }
                }
                else
                {
                    _legacyAliases[key] = value;
                }
            }

            QueueSaveLocked();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(
                $"[AgentRegistry] legacy migration failed: " +
                $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private AgentRegistrationRecord GetOrCreateLocked(string deviceId)
    {
        if (_records.TryGetValue(
                deviceId,
                out AgentRegistrationRecord? record))
        {
            return record;
        }

        record = new AgentRegistrationRecord
        {
            DeviceId = deviceId
        };
        _records[deviceId] = record;
        return record;
    }

    private static bool UpdateTrustedSerialLocked(
        AgentRegistrationRecord record,
        string? serial)
    {
        string? normalized = AgentIdentity.IsTrustedSerial(serial)
            ? serial!.Trim()
            : null;

        if (normalized == null ||
            string.Equals(
                record.TrustedSerial,
                normalized,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        record.TrustedSerial = normalized;
        return true;
    }

    private static bool UpdateHostLocked(
        AgentRegistrationRecord record,
        string? host)
    {
        string? normalized = AgentIdentity.NormalizeHost(host);
        if (normalized == null ||
            string.Equals(
                record.LastKnownIp,
                normalized,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        record.LastKnownIp = normalized;
        return true;
    }

    private void AddHistoryLocked(
        AgentRegistrationRecord record,
        string? previous,
        string? next,
        string reason,
        string actor,
        bool automaticRestore,
        bool agentApplied,
        bool explicitClear,
        long agentRevision)
    {
        if (string.Equals(
                previous ?? string.Empty,
                next ?? string.Empty,
                StringComparison.Ordinal) &&
            !explicitClear)
        {
            return;
        }

        record.History.Add(
            new AgentRegistrationHistoryEntry
            {
                DeviceId = record.DeviceId,
                PreviousUserId = previous,
                NewUserId = next,
                LastGoodUserId = record.LastGoodUserId,
                ChangedAtUtc = DateTime.UtcNow,
                Reason = NormalizeText(reason, 120),
                Actor = NormalizeText(actor, 80),
                AutomaticRestore = automaticRestore,
                AgentApplied = agentApplied,
                ExplicitClear = explicitClear,
                AgentRevision = agentRevision
            });
    }

    private void QueueSaveLocked()
    {
        _saveRequested = true;
        if (_saveTask != null &&
            !_saveTask.IsCompleted)
        {
            return;
        }

        _saveTask = Task.Run(SaveLoopAsync);
    }

    private async Task SaveLoopAsync()
    {
        while (true)
        {
            await Task.Delay(250).ConfigureAwait(false);
            AgentRegistrationDocument document;

            lock (_lock)
            {
                if (!_saveRequested)
                {
                    _saveTask = null;
                    return;
                }

                _saveRequested = false;
                document = CreateSnapshotLocked();
            }

            try
            {
                await WriteJsonAtomicallyAsync(
                        _filePath,
                        document,
                        createBackup: true)
                    .ConfigureAwait(false);
                lock (_lock)
                    _lastSaveError = null;
            }
            catch (Exception ex)
            {
                lock (_lock)
                {
                    _lastSaveError = ex;
                    Debug.WriteLine(
                        $"[AgentRegistry] save failed: " +
                        $"{ex.GetType().Name}: {ex.Message}");
                }

                return;
            }
        }
    }

    private AgentRegistrationDocument CreateSnapshotLocked()
    {
        return new AgentRegistrationDocument
        {
            FormatVersion = CurrentFormatVersion,
            SavedAtUtc = DateTime.UtcNow,
            Registrations = _records.Values
                .OrderBy(x => x.DeviceId)
                .Select(CloneRecord)
                .ToList(),
            UntrustedLegacyAliases =
                new Dictionary<string, string>(
                    _legacyAliases,
                    StringComparer.OrdinalIgnoreCase)
        };
    }

    private async Task WriteJsonAtomicallyAsync(
        string destinationPath,
        AgentRegistrationDocument document,
        bool createBackup)
    {
        string directory =
            Path.GetDirectoryName(destinationPath) ??
            _directory;
        Directory.CreateDirectory(directory);
        string tempPath =
            destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            document.SavedAtUtc = DateTime.UtcNow;
            string json = JsonSerializer.Serialize(
                document,
                _jsonOptions);
            AgentRegistrationDocument? verified =
                JsonSerializer.Deserialize<
                    AgentRegistrationDocument>(
                    json,
                    _jsonOptions);

            if (verified?.FormatVersion != CurrentFormatVersion ||
                verified.Registrations == null)
            {
                throw new JsonException(
                    "Serialized registry did not validate.");
            }

            await using (var stream = new FileStream(
                       tempPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       81920,
                       FileOptions.WriteThrough |
                       FileOptions.Asynchronous |
                       FileOptions.SequentialScan))
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(json);
                await stream.WriteAsync(bytes).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            if (createBackup && File.Exists(destinationPath))
                CreateBackup(destinationPath);

            File.Move(tempPath, destinationPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    private void CreateBackup(string sourcePath)
    {
        Directory.CreateDirectory(BackupDirectory);
        string timestamp =
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-ffff");
        string destination = Path.Combine(
            BackupDirectory,
            $"agent-registry-v2-{timestamp}.json");

        File.Copy(sourcePath, destination);

        foreach (string stale in Directory
                     .GetFiles(
                         BackupDirectory,
                         "agent-registry-v2-*.json")
                     .OrderByDescending(File.GetLastWriteTimeUtc)
                     .Skip(5))
        {
            File.Delete(stale);
        }
    }

    private async Task<AgentRegistrationDocument>
        ReadImportDocumentAsync(string sourcePath)
    {
        FileInfo file = new(sourcePath);
        if (!file.Exists)
            throw new FileNotFoundException(
                "가져올 파일을 찾을 수 없습니다.",
                sourcePath);

        if (file.Length <= 0 ||
            file.Length > MaximumImportBytes)
        {
            throw new InvalidDataException(
                $"지원하는 파일 크기는 1~" +
                $"{MaximumImportBytes} bytes입니다.");
        }

        string json =
            await File.ReadAllTextAsync(sourcePath)
                .ConfigureAwait(false);
        AgentRegistrationDocument? document =
            JsonSerializer.Deserialize<
                AgentRegistrationDocument>(
                json,
                _jsonOptions);

        if (document == null)
            throw new JsonException("등록 파일이 비어 있습니다.");

        if (document.FormatVersion > CurrentFormatVersion)
        {
            throw new NotSupportedException(
                $"지원하지 않는 데이터 버전입니다: " +
                document.FormatVersion);
        }

        if (document.Registrations == null)
            throw new JsonException("registrations가 없습니다.");

        if (document.Registrations.Count > 256)
        {
            throw new InvalidDataException(
                "등록 항목이 너무 많습니다.");
        }

        return document;
    }

    private static bool IsPersistableRecord(
        AgentRegistrationRecord? record)
    {
        if (record == null ||
            !AgentIdentity.IsValidDeviceId(record.DeviceId) ||
            record.History == null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(record.LastGoodUserId) &&
            AgentIdentity.IsGeneratedName(
                record.LastGoodUserId,
                record.DeviceId,
                record.LastKnownIp,
                null))
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(record.UserId) ||
            record.NameExplicitlyCleared ||
            !AgentIdentity.IsGeneratedName(
                record.UserId,
                record.DeviceId,
                record.LastKnownIp,
                null);
    }

    private static bool RecordsEqual(
        AgentRegistrationRecord left,
        AgentRegistrationRecord right)
    {
        return string.Equals(
                left.UserId,
                right.UserId,
                StringComparison.Ordinal) &&
            string.Equals(
                left.LastGoodUserId,
                right.LastGoodUserId,
                StringComparison.Ordinal) &&
            left.NameExplicitlyCleared ==
                right.NameExplicitlyCleared;
    }

    private static void MergeMissingHistory(
        AgentRegistrationRecord target,
        AgentRegistrationRecord incoming)
    {
        var known = new HashSet<string>(
            target.History
                .Where(x =>
                    !string.IsNullOrWhiteSpace(
                        x.HistoryId))
                .Select(x => x.HistoryId),
            StringComparer.OrdinalIgnoreCase);

        foreach (AgentRegistrationHistoryEntry entry in
                 incoming.History ?? new())
        {
            if (string.IsNullOrWhiteSpace(entry.HistoryId) ||
                known.Add(entry.HistoryId))
            {
                target.History.Add(CloneHistory(entry));
            }
        }
    }

    private static void NormalizeRecord(
        AgentRegistrationRecord record)
    {
        record.DeviceId = record.DeviceId.Trim();
        record.UserId = NormalizeUserId(record.UserId);
        record.LastGoodUserId =
            NormalizeUserId(record.LastGoodUserId);

        if (AgentIdentity.IsGeneratedName(
                record.UserId,
                record.DeviceId,
                record.LastKnownIp,
                null))
        {
            record.UserId = record.NameExplicitlyCleared
                ? string.Empty
                : null;
        }

        if (AgentIdentity.IsGeneratedName(
                record.LastGoodUserId,
                record.DeviceId,
                record.LastKnownIp,
                null))
        {
            record.LastGoodUserId = null;
        }

        record.History ??= new();
    }

    private static string? NormalizeUserId(string? value)
    {
        if (value == null)
            return null;

        string normalized = value.Trim();
        return normalized.Length > 64
            ? normalized[..64]
            : normalized;
    }

    private static string NormalizeText(
        string? value,
        int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        string normalized = new string(
            value.Trim()
                .Where(ch => !char.IsControl(ch))
                .Take(maxLength)
                .ToArray());
        return normalized;
    }

    private static AgentRegistrationRecord CloneRecord(
        AgentRegistrationRecord record)
    {
        return new AgentRegistrationRecord
        {
            DeviceId = record.DeviceId,
            UserId = record.UserId,
            LastGoodUserId = record.LastGoodUserId,
            TrustedSerial = record.TrustedSerial,
            LastKnownIp = record.LastKnownIp,
            LastSeenUtc = record.LastSeenUtc,
            NameExplicitlyCleared = record.NameExplicitlyCleared,
            LastAgentRevision = record.LastAgentRevision,
            LastLocalSequence = record.LastLocalSequence,
            History = record.History
                .Select(CloneHistory)
                .ToList()
        };
    }

    private static AgentRegistrationHistoryEntry CloneHistory(
        AgentRegistrationHistoryEntry entry)
    {
        return new AgentRegistrationHistoryEntry
        {
            HistoryId = entry.HistoryId,
            DeviceId = entry.DeviceId,
            PreviousUserId = entry.PreviousUserId,
            NewUserId = entry.NewUserId,
            LastGoodUserId = entry.LastGoodUserId,
            ChangedAtUtc = entry.ChangedAtUtc,
            Reason = entry.Reason,
            Actor = entry.Actor,
            AutomaticRestore = entry.AutomaticRestore,
            AgentApplied = entry.AgentApplied,
            ExplicitClear = entry.ExplicitClear,
            AgentRevision = entry.AgentRevision
        };
    }
}
