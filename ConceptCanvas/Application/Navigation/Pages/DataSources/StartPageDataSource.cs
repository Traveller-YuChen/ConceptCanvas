namespace ConceptCanvas.Application.Navigation.Pages.DataSources
{
    public sealed class StartPageDataSource
    {
        private readonly string _title;
        private readonly string _description;

        public StartPageDataSource(
            string title = "Start Page",
            string description = "This preview validates page lifecycle, controller orchestration, and datasource wiring.")
        {
            _title = title;
            _description = description;
        }

        public (string Title, string Description) Load()
        {
            return (_title, _description);
        }
    }
}

