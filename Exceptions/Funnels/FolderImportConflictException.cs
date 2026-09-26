namespace states.Exceptions.Funnels
{
    /// <summary>
    /// Папка уже импортирована в эту воронку — повторный импорт того же источника
    /// запрещён (unique-индекс по sourceFolderId); мидлвар маппит в 409.
    /// </summary>
    public class FolderImportConflictException(string message) : DomainException(message)
    {
    }
}
