using UserControl = System.Windows.Controls.UserControl;
using System.Windows;
using System.Windows.Media.Imaging;
using BambuMonitor.ViewModels;
using W=System.Windows.Controls;

namespace BambuMonitor.Views;

public partial class HistoryView : UserControl
{
    private void PreviewChanged(object sender,DependencyPropertyChangedEventArgs e)
    {
        if(sender is W.Button {IsLoaded:true})LoadPreview(sender,new RoutedEventArgs());
    }
    private async void LoadPreview(object sender,RoutedEventArgs e)
    {
        if(sender is not W.Button {Content:W.StackPanel panel,DataContext:DayJobItem item} button)return;
        var image=(W.Image)panel.Children[0];
        var label=(W.TextBlock)panel.Children[1];
        image.Source=null;
        label.Text="Buscando prévia…";
        try
        {
            var bitmap=await Task.Run(async ()=>{
                var path=await item.PreviewFile();
                if(path==null)return null;
                using var stream=System.IO.File.OpenRead(path);
                var bmp=new BitmapImage();
                bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;bmp.DecodePixelWidth=360;
                bmp.StreamSource=stream;bmp.EndInit();bmp.Freeze();
                return bmp;
            });
            if(button.DataContext!=item)return;
            image.Source=bitmap;
            label.Text=bitmap==null?"Sem imagem • Ver 3D":"Ver em 3D";
        }
        catch(Exception){if(button.DataContext==item)label.Text="Sem imagem • Ver 3D";}
    }
    private async void OpenModel(object sender,RoutedEventArgs e)
    {
        if(sender is not W.Button {DataContext:DayJobItem item} button)return;
        button.IsEnabled=false;
        try
        {
            var path=await item.ModelFile();
            var plate=item.Analysis?.PlateFileName;
            var mesh=await Task.Run(()=>ModelPreview.Read(path,plate));
            new ModelPreview(mesh){Owner=Window.GetWindow(this)}.Show();
        }
        catch(Exception ex){System.Windows.MessageBox.Show(ex.Message,"Prévia 3D");}
        finally{button.IsEnabled=true;}
    }
    public HistoryView()
    {
        InitializeComponent();
    }
}
