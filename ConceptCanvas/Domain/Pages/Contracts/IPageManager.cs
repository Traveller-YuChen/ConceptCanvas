using ConceptCanvas.Domain.Pages.Models;
using System.ComponentModel;

namespace ConceptCanvas.Domain.Pages.Contracts
{
    public interface IPageManager : INotifyPropertyChanged
    {
        object? CurrentPage { get; }
        Task<Guid> CreateAsync(PageDefinition definition, PageOpenOptions? options = null);
        Task ActivateAsync(Guid pageId);
        Task ReleaseAsync(Guid pageId);
        bool TryGetState(Guid pageId, out PageState? state);
        bool TryGetController(Guid pageId, out IPageController? controller);
    }
}