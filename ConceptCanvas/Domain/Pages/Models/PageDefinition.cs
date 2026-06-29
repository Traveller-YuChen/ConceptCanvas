namespace ConceptCanvas.Domain.Pages.Models
{
    public enum PageType
    {
        startPage,
        canvas,
        text,
        materialManager,
        styleManager,
        testPage,
        otherPage,
    }

    public enum PageCategory
    {
        File,
        View,
        Manager,
        Other,
    }

    public class PageDefinition
    {
        public PageType Type { get; }
        public PageCategory Category { get; }
        public bool IsUnique { get; }

        // Legacy icon source, kept for compatibility.
        public string IconSource { get; }

        // Tab icon presentation.
        public string IconGlyph { get; }
        public string IconFontFamily { get; }

        private PageDefinition(
            PageType type,
            PageCategory category,
            bool isUnique,
            string iconSource,
            string iconGlyph,
            string iconFontFamily)
        {
            Type = type;
            Category = category;
            IsUnique = isUnique;
            IconSource = iconSource;
            IconGlyph = iconGlyph;
            IconFontFamily = iconFontFamily;
        }

        public static readonly PageDefinition StartPage =
            new(
                PageType.startPage,
                PageCategory.View,
                true,
                "pack://application:,,,/Resources/Icons/Logo.png",
                "\uE80F", // Home
                "Segoe MDL2 Assets");

        public static readonly PageDefinition Canvas =
            new(
                PageType.canvas,
                PageCategory.View,
                false,
                "pack://application:,,,/Resources/Icons/Logo.png",
                "\uE160", // Pen workspace
                "Segoe MDL2 Assets");

        public static readonly PageDefinition Text =
            new(
                PageType.text,
                PageCategory.File,
                false,
                "pack://application:,,,/Resources/Icons/Logo.png",
                "\uE8A5", // Document
                "Segoe MDL2 Assets");

        public static readonly PageDefinition MaterialManager =
            new(
                PageType.materialManager,
                PageCategory.Manager,
                true,
                "pack://application:,,,/Resources/Icons/Logo.png",
                "\uE14C", // Library
                "Segoe MDL2 Assets");

        public static readonly PageDefinition StyleManager =
            new(
                PageType.styleManager,
                PageCategory.Manager,
                true,
                "pack://application:,,,/Resources/Icons/Logo.png",
                "\uE790", // Color
                "Segoe MDL2 Assets");

        public static readonly PageDefinition TestPage =
            new(
                PageType.testPage,
                PageCategory.View,
                false,
                "pack://application:,,,/Resources/Icons/Logo.png",
                "\uE9D9", // Beaker
                "Segoe MDL2 Assets");

        public static readonly PageDefinition OtherPage =
            new(
                PageType.otherPage,
                PageCategory.Other,
                false,
                "pack://application:,,,/Resources/Icons/Logo.png",
                "\uE946", // Generic page
                "Segoe MDL2 Assets");
    }
}

