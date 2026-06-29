using ConceptCanvas.Domain.Pages.Models;

namespace ConceptCanvas.Application.Navigation.Pages.DataSources
{
    public sealed class CanvasPageDataSource
    {
        private IReadOnlyList<CanvasBlockItem>? _cachedBlocks;

        public Task<IReadOnlyList<CanvasBlockItem>> LoadBlocksAsync(Guid pageId)
        {
            if (_cachedBlocks != null)
            {
                return Task.FromResult(_cachedBlocks);
            }

            _cachedBlocks = new List<CanvasBlockItem>
            {
                new() { Name = "Start Node", X = 80, Y = 40, ColorHex = "#6AA2FF" },
                new() { Name = "Idea Node", X = 240, Y = 120, ColorHex = "#7ECF95" },
                new() { Name = $"Page {pageId.ToString("N")[..6]}", X = 380, Y = 220, ColorHex = "#E7A96B" }
            };

            return Task.FromResult(_cachedBlocks);
        }

        public void Unload()
        {
            _cachedBlocks = null;
        }
    }
}

