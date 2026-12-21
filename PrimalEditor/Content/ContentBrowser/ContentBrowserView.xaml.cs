// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using PrimalEditor.Editors;
using PrimalEditor.GameProject;
using PrimalEditor.Utilities.Controls;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PrimalEditor.Content;

class DataSizeToStringConverter : IValueConverter
{
    private static readonly string[] _sizeSuffixes =
               ["B", "KB", "MB", "GB", "TB", "PB", "EB", "ZB", "YB"];

    private static string SizeSuffix(long value, int decimalPlaces = 1)
    {
        if (value <= 0 || decimalPlaces < 0) return string.Empty;

        // mag is 0 for bytes, 1 for KB, 2, for MB, etc.
        int mag = (int)Math.Log(value, 1024);

        // 1L << (mag * 10) == 2 ^ (10 * mag) 
        // [i.e. the number of bytes in the unit corresponding to mag]
        decimal adjustedSize = (decimal)value / (1L << (mag * 10));

        // make adjustment when the value is large enough that
        // it would round up to 1000 or more
        if (Math.Round(adjustedSize, decimalPlaces) >= 1000)
        {
            mag += 1;
            adjustedSize /= 1024;
        }

        return string.Format("{0:n" + decimalPlaces + "} {1}", adjustedSize, _sizeSuffixes[mag]);
    }
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return (value is long size) ? SizeSuffix(size, 0) : null;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

class ImageToRectConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is Image img)
        {
            return new Rect(0, 0, img.ActualWidth, img.ActualHeight);
        }

        return new Rect(0, 0, ContentInfo.IconWidth, ContentInfo.IconWidth);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

class PlainView : ViewBase
{
    public static readonly DependencyProperty ItemContainerStyleProperty =
      ItemsControl.ItemContainerStyleProperty.AddOwner(typeof(PlainView));

    public Style ItemContainerStyle
    {
        get { return (Style)GetValue(ItemContainerStyleProperty); }
        set { SetValue(ItemContainerStyleProperty, value); }
    }

    public static readonly DependencyProperty ItemTemplateProperty =
        ItemsControl.ItemTemplateProperty.AddOwner(typeof(PlainView));

    public DataTemplate ItemTemplate
    {
        get { return (DataTemplate)GetValue(ItemTemplateProperty); }
        set { SetValue(ItemTemplateProperty, value); }
    }

    public static readonly DependencyProperty ItemWidthProperty =
        WrapPanel.ItemWidthProperty.AddOwner(typeof(PlainView));

    public double ItemWidth
    {
        get { return (double)GetValue(ItemWidthProperty); }
        set { SetValue(ItemWidthProperty, value); }
    }

    public static readonly DependencyProperty ItemHeightProperty =
        WrapPanel.ItemHeightProperty.AddOwner(typeof(PlainView));

    public double ItemHeight
    {
        get { return (double)GetValue(ItemHeightProperty); }
        set { SetValue(ItemHeightProperty, value); }
    }

    protected override object DefaultStyleKey => new ComponentResourceKey(GetType(), "PlainViewResourceId");
}

/// <summary>
/// Interaction logic for ContentBrowserView.xaml
/// </summary>
partial class ContentBrowserView : UserControl, IDisposable
{
    private string _sortedProperty = nameof(ContentInfo.FileName);
    private ListSortDirection _sortDirection;
    private Point _clickPosition;
    private bool _capturedLeft;
    private bool _startDrag;
    private bool _isBoxSelecting;
    private bool _boxSelectionAdditive;
    private Point _boxSelectionStart;
    private HashSet<ContentInfo> _boxSelectionOriginalItems = [];
    private bool _isFolderContentDragOver;

    public SelectionMode SelectionMode
    {
        get => (SelectionMode)GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    public static readonly DependencyProperty SelectionModeProperty =
        DependencyProperty.Register(nameof(SelectionMode), typeof(SelectionMode), typeof(ContentBrowserView), new PropertyMetadata(SelectionMode.Extended));

    public FileAccess FileAccess
    {
        get => (FileAccess)GetValue(FileAccessProperty);
        set => SetValue(FileAccessProperty, value);
    }

    public static readonly DependencyProperty FileAccessProperty =
        DependencyProperty.Register(nameof(FileAccess), typeof(FileAccess), typeof(ContentBrowserView), new PropertyMetadata(FileAccess.ReadWrite));


    public bool AllowImport
    {
        get => (bool)GetValue(AllowImportProperty);
        set => SetValue(AllowImportProperty, value);
    }

    public static readonly DependencyProperty AllowImportProperty =
        DependencyProperty.Register(nameof(AllowImport), typeof(bool), typeof(ContentBrowserView), new PropertyMetadata(false));

    internal ContentInfo SelectedItem
    {
        get => (ContentInfo)GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public static readonly DependencyProperty SelectedItemProperty =
        DependencyProperty.Register(nameof(SelectedItem), typeof(ContentInfo), typeof(ContentBrowserView), new PropertyMetadata(null));

    public ContentBrowserView()
    {
        DataContext = null;
        InitializeComponent();
        Loaded += OnContentBrowserLoaded;
    }

    private void OnContentBrowserLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnContentBrowserLoaded;
        if (Application.Current?.MainWindow != null)
        {
            Application.Current.MainWindow.DataContextChanged += OnProjectChanged;
        }

        OnProjectChanged(null, new DependencyPropertyChangedEventArgs(DataContextProperty, null, Project.Current));
        folderListView.AddHandler(Thumb.DragDeltaEvent, new DragDeltaEventHandler(Thumb_DragDelta), true);
        folderListView.Items.SortDescriptions.Add(new SortDescription(_sortedProperty, _sortDirection));
    }

    private void Thumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (e.OriginalSource is Thumb thumb &&
            thumb.TemplatedParent is GridViewColumnHeader header)
        {
            if (header.Column.ActualWidth < 50)
            {
                header.Column.Width = 50;
            }
            else if (header.Column.ActualWidth > 250)
            {
                header.Column.Width = 250;
            }
        }
    }

    private void OnProjectChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        (DataContext as ContentBrowser)?.Dispose();
        DataContext = null;
        if (e.NewValue is Project project)
        {
            Debug.Assert(e.NewValue == Project.Current);
            var contentBrowser = new ContentBrowser(project);
            contentBrowser.PropertyChanged += OnSelectedFolderChanged;
            DataContext = contentBrowser;
        }
    }

    private void OnSelectedFolderChanged(object sender, PropertyChangedEventArgs e)
    {
        var vm = sender as ContentBrowser;
        if (e.PropertyName == nameof(vm.SelectedFolder) && !string.IsNullOrEmpty(vm.SelectedFolder))
        {
            GeneratePathStackButtons();
        }
    }

    private void GeneratePathStackButtons()
    {
        var vm = DataContext as ContentBrowser;
        var path = Directory.GetParent(Path.TrimEndingDirectorySeparator(vm.SelectedFolder)).FullName;
        var contentPath = Path.TrimEndingDirectorySeparator(vm.ContentFolder);

        pathStack.Children.RemoveRange(1, pathStack.Children.Count - 1);
        if (vm.SelectedFolder == vm.ContentFolder) goto _addCurrentDirectory;
        string[] paths = new string[3];
        string[] labels = new string[3];

        int i;
        for (i = 0; i < 3; ++i)
        {
            paths[i] = path;
            labels[i] = path[(path.LastIndexOf(Path.DirectorySeparatorChar) + 1)..];
            if (path == contentPath) break;
            path = path[..path.LastIndexOf(Path.DirectorySeparatorChar)];
        }

        if (i == 3) i = 2;
        for (; i >= 0; --i)
        {
            var btn = new Button()
            {
                DataContext = paths[i],
                Content = new TextBlock() { Text = labels[i], TextTrimming = TextTrimming.CharacterEllipsis }
            };
            pathStack.Children.Add(btn);
            if (i > 0) pathStack.Children.Add(new System.Windows.Shapes.Path());
        }

        pathStack.Children.Add(new System.Windows.Shapes.Path());

_addCurrentDirectory:
        pathStack.Children.Add(new TextBlock()
        {
            Text = $"[ {Path.GetFileName(Path.TrimEndingDirectorySeparator(vm.SelectedFolder))} ]",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.White,
            Margin = new(5, 0, 5, 0),
        });
    }

    private void OnPathStack_Button_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ContentBrowser vm && sender is Button { DataContext: string path })
        {
            vm.SelectedFolder = path;
        }
    }

    private void OnGridViewColumnHeader_Click(object sender, RoutedEventArgs e)
    {
        var column = sender as GridViewColumnHeader;
        var sortBy = column.Tag.ToString();

        folderListView.Items.SortDescriptions.Clear();
        var newDir = ListSortDirection.Ascending;
        if (_sortedProperty == sortBy && _sortDirection == newDir)
        {
            newDir = ListSortDirection.Descending;
        }

        _sortDirection = newDir;
        _sortedProperty = sortBy;

        folderListView.Items.SortDescriptions.Add(new SortDescription(sortBy, newDir));
    }

    private void OnContent_Item_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var info = (sender as FrameworkElement).DataContext as ContentInfo;
        ExecuteSelection(info);
    }

    private void OnContent_Item_KeyDown(object sender, KeyEventArgs e)
    {
        var info = (sender as FrameworkElement).DataContext as ContentInfo;
        if (e.Key == Key.Enter)
        {
            ExecuteSelection(info);
        }
        else if (e.Key == Key.F2)
        {
            TryEdit(folderListView, info.FullPath);
        }
    }

    private void ExecuteSelection(ContentInfo info)
    {
        if (info == null) return;

        if (info.IsDirectory)
        {
            var vm = DataContext as ContentBrowser;
            vm.SelectedFolder = info.FullPath;
        }
        else if (FileAccess.HasFlag(FileAccess.Read))
        {
            if (Asset.TryGetAssetInfo(info.FullPath) is { } assetInfo)
            {
                OpenAssetEditor(assetInfo);
            }
        }
    }

    internal static IAssetEditor OpenAssetEditor(AssetInfo info)
    {
        IAssetEditor editor = null;
        try
        {
            switch (info.Type)
            {
                case AssetType.Animation:
                    editor = OpenEditorPanel<AnimationEditorView>(info, "Animation Editor", true);
                    break;
                case AssetType.Audio: break;
                case AssetType.Material: break;
                case AssetType.Mesh:
                    editor = OpenEditorPanel<GeometryEditorView>(info, "Geometry Editor", true);
                    break;
                case AssetType.Skeleton:
                    editor = OpenEditorPanel<SkeletonEditorView>(info, "Skeleton Editor", true);
                    break;
                case AssetType.Texture:
                    editor = OpenEditorPanel<TextureEditorView>(info, "Texture Editor", false);
                    break;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.Message);
        }

        return editor;
    }

    private static IAssetEditor OpenEditorPanel<T>(AssetInfo info, string title, bool enableWindowTransparency)
        where T : FrameworkElement, new()
    {
        // First look for a window that's already open and is displaying the same asset.
        foreach (Window window in Application.Current.Windows)
        {
            if (window.Content is FrameworkElement content &&
                content.DataContext is IAssetEditor editor &&
                editor.CheckAssetGuid(info.Guid))
            {
                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                window.Activate();
                return editor;
            }
        }

        // If not already open in an asset editor, we create a new window and load the asset.
        var newEditor = CreateEditorWindow<T>(title, enableWindowTransparency);
        (newEditor.DataContext as IAssetEditor).SetAsset(info);
        return newEditor.DataContext as IAssetEditor;
    }

    private static FrameworkElement CreateEditorWindow<T>(string title, bool enableWindowTransparency)
        where T : FrameworkElement, new()
    {
        var newEditor = new T();
        Debug.Assert(newEditor.DataContext is IAssetEditor);

        var win = new Window()
        {
            Content = newEditor,
            Title = title,
            Owner = Application.Current.MainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Style = Application.Current.FindResource("PrimalWindowStyle") as Style,
            AllowsTransparency = enableWindowTransparency,
        };

        win.Show();
        return newEditor;
    }

    private void OnListViewEx_Drop(object sender, DragEventArgs e)
    {
        var vm = DataContext as ContentBrowser;
        if (Directory.Exists(vm.SelectedFolder) && e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files?.Length > 0)
            {
                OpenImportSettingsConfigurator(files, vm.SelectedFolder);
                e.Handled = true;
            }
        }

        e.Effects = DragDropEffects.None;
        SetFolderContentDragHighlight(false);
    }

    private static void OpenImportSettingsConfigurator(string[] files, string selectedFolder, bool forceOpen = false)
    {
        ConfigureImportSettings settingsConfigurator = null;
        // First, look for a window with this DataContext and add files to be configured for import.
        foreach (Window win in Application.Current.Windows)
        {
            if (win.DataContext is ConfigureImportSettings cfg)
            {
                if (files?.Length > 0)
                {
                    cfg.AddFiles(files, selectedFolder);
                }

                settingsConfigurator = cfg;
                win.Activate();
                break;
            }
        }

        // If the window wasn't already open, create and show a new one.
        if (settingsConfigurator == null)
        {
            settingsConfigurator = (files?.Length > 0) ? new(files, selectedFolder) : new(selectedFolder);
            if (settingsConfigurator.FileCount > 0 || forceOpen)
            {
                new ConfigureImportSettingsWindow()
                {
                    DataContext = settingsConfigurator,
                    Owner = Application.Current.MainWindow,
                }.Show();
            }
        }
    }

    private void OnFolderContent_ListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var item = folderListView.SelectedItem as ContentInfo;
        SelectedItem = item?.IsDirectory == true ? null : item;
    }

    private void OnFolderContent_ListView_PreviewMouse_LBD(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        var item = source?.FindVisualParent<ListViewItemEx>();
        if (item != null)
        {
            _clickPosition = e.GetPosition(this);
            _capturedLeft = true;
            return;
        }

        if (source?.FindVisualParent<GridViewColumnHeader>() != null ||
            source?.FindVisualParent<ScrollBar>() != null)
            return;

        if (SelectionMode == SelectionMode.Single)
        {
            folderListView.UnselectAll();
            return;
        }

        _isBoxSelecting = true;
        _boxSelectionAdditive = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        _boxSelectionStart = e.GetPosition(folderListView);
        _clickPosition = e.GetPosition(this);
        _capturedLeft = false;
        _boxSelectionOriginalItems = _boxSelectionAdditive
            ? [.. folderListView.SelectedItems.OfType<ContentInfo>()]
            : [];

        if (!_boxSelectionAdditive)
        {
            folderListView.UnselectAll();
        }

        Mouse.Capture(folderListView, CaptureMode.SubTree);
    }

    private void OnFolderContent_ListView_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isBoxSelecting)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                UpdateBoxSelection(e.GetPosition(folderListView));
            }
            return;
        }

        if (_capturedLeft && e.LeftButton == MouseButtonState.Pressed)
        {
            var mousePosition = e.GetPosition(this);
            var diff = mousePosition - _clickPosition;

            // NOTE: SystemParameters.MinimumHorizontalDragDistance etc. are too small for this use-case.
            if (diff.LengthSquared > 100.0)
            {
                _startDrag = true;

                var files = new List<string>();
                foreach (ContentInfo item in folderListView.SelectedItems)
                {
                    files.Add(item.FullPath);
                }

                if (files.Count > 0)
                {
                    var fileArray = files.ToArray();
                    var dataObj = new DataObject(DataFormats.FileDrop, fileArray);
                    DragDrop.DoDragDrop(folderListView, dataObj, DragDropEffects.Copy);
                }

                _startDrag = false;
                _capturedLeft = false;
            }
        }
        else
        {
            _capturedLeft = false;
            _startDrag = false;
        }
    }

    private void OnFolderContent_ListView_PreviewMouse_LBU(object sender, MouseButtonEventArgs e)
    {
        if (!_isBoxSelecting) return;

        _isBoxSelecting = false;
        selectionRectangle.Visibility = Visibility.Collapsed;
        _boxSelectionOriginalItems.Clear();
        Mouse.Capture(null);
        e.Handled = true;
    }

    private void UpdateBoxSelection(Point mousePosition)
    {
        var selection = new Rect(_boxSelectionStart, mousePosition);
        if (selection.Width < 2 && selection.Height < 2)
        {
            selectionRectangle.Visibility = Visibility.Collapsed;
            return;
        }

        Canvas.SetLeft(selectionRectangle, selection.Left);
        Canvas.SetTop(selectionRectangle, selection.Top);
        selectionRectangle.Width = selection.Width;
        selectionRectangle.Height = selection.Height;
        selectionRectangle.Visibility = Visibility.Visible;

        for (var index = 0; index < folderListView.Items.Count; ++index)
        {
            if (folderListView.ItemContainerGenerator.ContainerFromIndex(index) is not ListViewItemEx item)
                continue;

            var itemBounds = item.TransformToAncestor(folderListView).TransformBounds(new Rect(item.RenderSize));
            var intersects = selection.IntersectsWith(itemBounds);
            var wasSelected = _boxSelectionOriginalItems.Contains(item.DataContext as ContentInfo);
            item.IsSelected = intersects || (_boxSelectionAdditive && wasSelected);
        }
    }

    private static void TryEdit(ListBoxItem item)
    {
        var textBox = item.FindVisualChild<TextBox>();
        if (textBox != null)
        {
            textBox.Visibility = Visibility.Visible;
            textBox.Focus();
        }
    }

    private static bool TryEdit(ListView list, string path)
    {
        foreach (ContentInfo item in list.Items)
        {
            if (item.FullPath == path)
            {
                var listBoxItem = list.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;
                listBoxItem.IsSelected = true;
                list.SelectedItem = item;
                list.SelectedIndex = list.Items.IndexOf(item);
                TryEdit(listBoxItem);
                return true;
            }
        }

        return false;
    }

    private async void OnCreateNewFolder(object sender, RoutedEventArgs e)
    {
        var vm = DataContext as ContentBrowser;
        var path = vm.SelectedFolder;
        if (!Path.EndsInDirectorySeparator(path)) path += Path.DirectorySeparatorChar;
        var folder = "NewFolder";
        var index = 1;
        while (Directory.Exists(path + folder))
        {
            folder = $"NewFolder{index++:0#}";
        }

        folder = path + folder;

        try
        {
            Directory.CreateDirectory(folder);
            var waitCounter = 0;
            // Wait up to 3 seconds for the OS to create the folder and
            // our file system watcher to make a new entry in Content Browser.
            while (waitCounter < 30 && !TryEdit(folderListView, folder))
            {
                await Task.Run(static () => Thread.Sleep(100));
                ++waitCounter;
            }
        }
        catch (Exception ex)
        {

            Debug.WriteLine(ex.Message);
            Debug.WriteLine($"Error: failed to create new folder: {folder}\n{ex.Message}");
        }
    }

    public void Dispose()
    {
        if (Application.Current?.MainWindow != null)
        {
            Application.Current.MainWindow.DataContextChanged -= OnProjectChanged;
        }

        (DataContext as ContentBrowser)?.Dispose();
        DataContext = null;
    }

    private void OnFolderContent_ListView_DragEnter(object sender, DragEventArgs e)
    {
        if (_startDrag || _isFolderContentDragOver)
            return;

        SetFolderContentDragHighlight(true);
    }

    private void OnFolderContent_ListView_DragLeave(object sender, DragEventArgs e)
    {
        var point = e.GetPosition(folderListView);
        var bounds = new Rect(0, 0, folderListView.ActualWidth, folderListView.ActualHeight);
        if (bounds.Contains(point))
            return;

        SetFolderContentDragHighlight(false);
    }

    private void SetFolderContentDragHighlight(bool isHighlighted)
    {
        _isFolderContentDragOver = isHighlighted;

        if (folderListView.BorderBrush is not SolidColorBrush brush || brush.Color != Colors.Moccasin)
        {
            brush = new SolidColorBrush(Colors.Moccasin);
            folderListView.BorderBrush = brush;
        }

        var animation = new DoubleAnimation { To = isHighlighted ? 0.7 : 0, Duration = TimeSpan.FromMilliseconds(100) };
        brush.BeginAnimation(Brush.OpacityProperty, animation);
    }

    private void OnOpenImportSettingsConfigurator_Button_Click(object sender, RoutedEventArgs e)
    {
        var vm = DataContext as ContentBrowser;
        OpenImportSettingsConfigurator(null, vm.SelectedFolder, true);
    }

    private async void OnOpenExplorer_Button_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ContentBrowser browser || string.IsNullOrEmpty(browser.SelectedFolder))
            return;

        var folderPath = browser.SelectedFolder;
        var selectedPaths = folderListView.SelectedItems.OfType<ContentInfo>().Select(static item => item.FullPath).ToArray();

        try
        {
            await Task.Run(() => OpenShellFolderAndSelectItems(folderPath, selectedPaths));
        }
        catch (Exception ex) when (ex is COMException or Win32Exception)
        {
            MessageBox.Show(ex.Message, "Unable to open folder in Explorer", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void OpenShellFolderAndSelectItems(string folderPath, string[] selectedPaths)
    {
        if (selectedPaths.Length == 0)
        {
            Process.Start(new ProcessStartInfo(folderPath) { UseShellExecute = true });
            return;
        }

        var folderPidl = IntPtr.Zero;
        var childPidlsBuffer = IntPtr.Zero;
        var itemPidls = new List<IntPtr>();
        try
        {
            folderPidl = ParseShellDisplayName(folderPath);
            var childPidls = new IntPtr[selectedPaths.Length];

            for (var index = 0; index < selectedPaths.Length; ++index)
            {
                var itemPidl = ParseShellDisplayName(selectedPaths[index]);
                itemPidls.Add(itemPidl);
                childPidls[index] = ILFindLastID(itemPidl);
            }

            if (childPidls.Length > 0)
            {
                childPidlsBuffer = Marshal.AllocHGlobal(IntPtr.Size * childPidls.Length);
                for (var index = 0; index < childPidls.Length; ++index)
                {
                    Marshal.WriteIntPtr(childPidlsBuffer, index * IntPtr.Size, childPidls[index]);
                }
            }

            var result = SHOpenFolderAndSelectItems(folderPidl, (uint)childPidls.Length, childPidlsBuffer, 0);
            if (result < 0)
            {
                Marshal.ThrowExceptionForHR(result);
            }
        }
        finally
        {
            if (childPidlsBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(childPidlsBuffer);
            }

            foreach (var itemPidl in itemPidls)
            {
                ILFree(itemPidl);
            }

            if (folderPidl != IntPtr.Zero)
            {
                ILFree(folderPidl);
            }
        }
    }

    private static IntPtr ParseShellDisplayName(string path)
    {
        var result = SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _);
        if (result < 0)
        {
            if (pidl != IntPtr.Zero)
            {
                ILFree(pidl);
            }

            Marshal.ThrowExceptionForHR(result);
        }

        return pidl;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string name, IntPtr bindingContext, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

    [LibraryImport("shell32.dll")]
    private static partial IntPtr ILFindLastID(IntPtr pidl);

    [LibraryImport("shell32.dll")]
    private static partial void ILFree(IntPtr pidl);

    [LibraryImport("shell32.dll")]
    private static partial int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint itemCount, IntPtr itemPidls, uint flags);
}
