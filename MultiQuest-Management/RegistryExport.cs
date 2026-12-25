using System;
using System.IO;
using System.Threading.Tasks;

namespace MultiQuest_Management;

internal static class RegistryExport
{
    internal static async Task<string> SaveAsync(
        AgentNameRecoveryStore store, string? testRoot, string? selectedPath)
    {
        string path;
        if (testRoot != null)
        {
            if (!Path.IsPathFullyQualified(testRoot) || selectedPath != null)
                throw new InvalidOperationException("격리된 시험 경로를 확인하세요.");
            string expected = Path.Combine(testRoot, "AgentRegistry", "agent-registry-v2.json");
            if (!string.Equals(Path.GetFullPath(expected), Path.GetFullPath(store.RegistryFilePath),
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("시험 등록 정보가 아닙니다.");
            string folder = Directory.CreateDirectory(Path.Combine(testRoot, "Exports")).FullName;
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("연결된 폴더에 시험 정보를 저장할 수 없습니다.");
            path = Path.Combine(folder, $"registry-{Guid.NewGuid():N}.json");
        }
        else
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(selectedPath);
            path = Path.GetFullPath(selectedPath);
            if (string.Equals(path, Path.GetFullPath(store.RegistryFilePath), StringComparison.OrdinalIgnoreCase))
                throw new IOException("현재 사용 중인 등록 파일과 다른 위치를 선택하세요.");
        }
        await store.ExportAsync(path).ConfigureAwait(false);
        if (testRoot != null)
        {
            var preview = await store.PreviewImportAsync(path).ConfigureAwait(false);
            if (preview.InvalidEntries != 0)
                throw new InvalidDataException("시험용 등록 파일을 다시 확인할 수 없습니다.");
        }
        return path;
    }
}
