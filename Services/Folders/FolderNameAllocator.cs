using System.Text.RegularExpressions;

namespace states.Services.Folders
{
    /// <summary>
    /// Раздаёт свободные имена папок в пределах воронки: при совпадении добавляет номер
    /// «Имя (2)», «Имя (3)», … — как Windows/Google Drive. Сравнение без учёта регистра
    /// и крайних пробелов; уже выданные имена тоже считаются занятыми, поэтому одна
    /// инстанция обслуживает весь пакет (две исходные папки «Шаблоны» → «Шаблоны», «Шаблоны (2)»).
    /// Существующий суффикс не наслаивается: «Шаблоны (2)» при занятом имени → «Шаблоны (3)».
    /// </summary>
    internal sealed class FolderNameAllocator
    {
        private static readonly Regex NumberSuffix = new(@"^(?<base>.+?)\s\((?<n>\d+)\)$", RegexOptions.Compiled);

        private readonly HashSet<string> taken;

        public FolderNameAllocator(IEnumerable<string?> existingNames)
        {
            taken = new HashSet<string>(
                existingNames.Where(n => n != null).Select(n => n!.Trim()),
                StringComparer.OrdinalIgnoreCase);
        }

        public string Allocate(string name)
        {
            var trimmed = (name ?? string.Empty).Trim();
            if (taken.Add(trimmed))
                return trimmed;

            var match = NumberSuffix.Match(trimmed);
            var baseName = match.Success ? match.Groups["base"].Value : trimmed;

            for (var n = 2; ; n++)
            {
                var candidate = $"{baseName} ({n})";
                if (taken.Add(candidate))
                    return candidate;
            }
        }
    }
}
