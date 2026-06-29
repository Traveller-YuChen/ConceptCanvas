using ConceptCanvas.Domain.Pages.Models;

namespace ConceptCanvas.Domain.Pages.Contracts
{
    public interface IPageFactory
    {
        IPageController Create(PageDefinition definition, Guid pageId, PageState state, PageOpenOptions? options = null);
    }
}
