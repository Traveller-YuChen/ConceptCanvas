namespace ConceptCanvas.Workspace
{
    public interface IPageFactory
    {
        IPageController Create(PageDefinition definition, Guid pageId, PageState state, PageOpenOptions? options = null);
    }
}
