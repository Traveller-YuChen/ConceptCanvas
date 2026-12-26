namespace ConceptCanvas.Home
{
    public sealed class StartPageDataSource
    {
        private readonly string _title;
        private readonly string _description;

        public StartPageDataSource(
            string title = "概念画布",
            string description = "写下想法，梳理概念之间的联系。")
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

