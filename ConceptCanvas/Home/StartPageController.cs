using ConceptCanvas.Workspace;
namespace ConceptCanvas.Home
{
    public sealed class StartPageController : PageControllerBase
    {
        private readonly StartPageDataSource _dataSource;
        private string _title = "Start";
        private string _description = string.Empty;

        public StartPageController(Guid pageId, PageState state, object view, StartPageDataSource dataSource)
            : base(pageId, state, view, "StartPage")
        {
            _dataSource = dataSource;
        }

        public string Title
        {
            get => _title;
            private set
            {
                _title = value;
                NotifyPropertyChanged(nameof(Title));
            }
        }

        public string Description
        {
            get => _description;
            private set
            {
                _description = value;
                NotifyPropertyChanged(nameof(Description));
            }
        }

        protected override Task OnInitializeAsync()
        {
            (Title, Description) = _dataSource.Load();
            return Task.CompletedTask;
        }
    }
}
