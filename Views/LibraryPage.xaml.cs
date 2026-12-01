using Yuzo.Services;
using Yuzo.ViewModels;

namespace Yuzo.Views;

public partial class LibraryPage : ContentPage
{
    private readonly LibraryViewModel _vm;
    private int _layoutSpan = 2;
    private bool _isAlbumGrid = true;

    public LibraryPage(LibraryViewModel vm, PlaybackService playback)
    {
        InitializeComponent();
        _vm = vm;
        BindingContext = vm;
        PlaybackBarHost.Content = new PlaybackBarView(playback);
        SizeChanged += (_, _) => UpdateAlbumColumns();
        LibraryItems.SizeChanged += (_, _) => UpdateAlbumColumns();
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LibraryViewModel.SelectedView)
                or nameof(LibraryViewModel.IsDetailView))
                UpdateAlbumColumns();
        };
    }

    private void UpdateAlbumColumns()
    {
        const double cardWidth = 150;
        const double itemSpacing = 12;
        var span = _vm.SelectedView == "Albums" && !_vm.IsDetailView
            ? Math.Max(1, (int)((LibraryItems.Width + itemSpacing) / (cardWidth + itemSpacing)))
            : 1;
        var isAlbumGrid = _vm.SelectedView == "Albums" && !_vm.IsDetailView && span > 1;

        if (span == _layoutSpan && isAlbumGrid == _isAlbumGrid)
            return;

        _layoutSpan = span;
        _isAlbumGrid = isAlbumGrid;
        LibraryItems.ItemsLayout = isAlbumGrid
            ? new GridItemsLayout(ItemsLayoutOrientation.Vertical)
            {
                Span = span,
                HorizontalItemSpacing = itemSpacing,
                VerticalItemSpacing = 20,
            }
            : new LinearItemsLayout(ItemsLayoutOrientation.Vertical)
            {
                ItemSpacing = 12,
            };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.OnAppearingAsync();
    }
}