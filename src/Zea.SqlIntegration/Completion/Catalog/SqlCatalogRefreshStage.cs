namespace Zea.SqlIntegration.Completion;

public enum SqlCatalogRefreshStage
{
    CheckingEditor,
    PreparingQuery,
    ReadingSchema,
    VerifyingSchema,
    RestoringEditor,
    SavingCache,
    BuildingIndex
}
