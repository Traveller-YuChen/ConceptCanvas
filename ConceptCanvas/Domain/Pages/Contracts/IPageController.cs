namespace ConceptCanvas.Domain.Pages.Contracts
{
    public interface IPageController
    {
        Guid PageId { get; }
        object View { get; }
        Task InitializeAsync();
        Task ActivateAsync();
        Task DeactivateAsync();
        Task DisposeAsync();
    }
}