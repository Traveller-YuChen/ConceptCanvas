using ConceptCanvas.CanvasEditor;
using ConceptCanvas.Home;
using ConceptCanvas.TextEditor;
using System.Windows;

namespace ConceptCanvas.Workspace
{
    public class DefaultPageFactory : IPageFactory
    {
        public IPageController Create(PageDefinition definition, Guid pageId, PageState state, PageOpenOptions? options = null)
        {
            IPageController controller = definition.Type switch
            {
                PageType.startPage => new StartPageController(pageId, state, new StartPageView(), new StartPageDataSource()),
                PageType.text => new TextPageController(pageId, state, new TextPageView(), new TextPageDataSource(), options),
                PageType.canvas => new CanvasPageController(pageId, state, new CanvasPageView()),
                PageType.resourceManager => new ResourceManagement.ResourcePageController(pageId, state),
                _ => new StartPageController(
                    pageId,
                    state,
                    new StartPageView(),
                    new StartPageDataSource(
                        title: $"{definition.Type} · 预览",
                        description: "此页面仍在开发中。你可以先新建文本或打开本地文件。"))
            };
            ((FrameworkElement)controller.View).DataContext = controller;
            return controller;
        }
    }
}
