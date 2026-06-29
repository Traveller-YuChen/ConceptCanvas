using ConceptCanvas.Application.Navigation.Pages.Controllers;
using ConceptCanvas.Application.Navigation.Pages.DataSources;
using ConceptCanvas.Domain.Pages.Contracts;
using ConceptCanvas.Domain.Pages.Models;

namespace ConceptCanvas.Application.Navigation.Pages.Controllers
{
    public class DefaultPageFactory : IPageFactory
    {
        public IPageController Create(PageDefinition definition, Guid pageId, PageState state, PageOpenOptions? options = null)
        {
            return definition.Type switch
            {
                PageType.startPage => new StartPageController(pageId, state, new StartPageDataSource()),
                PageType.text => new TextPageController(pageId, state, new TextPageDataSource(), options),
                PageType.canvas => new CanvasPageController(pageId, state, new CanvasPageDataSource(), options),
                _ => new StartPageController(
                    pageId,
                    state,
                    new StartPageDataSource(
                        title: $"{definition.Type} (Preview)",
                        description: "This page type is not implemented yet. StartPage is used as placeholder."))
            };
        }
    }
}
