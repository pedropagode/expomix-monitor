using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using W = System.Windows.Controls;

namespace BambuMonitor.Services;
internal sealed class NetworkClientWindow : Window
{
    readonly W.TextBox user=new(), value=new();
    readonly W.PasswordBox password=new();
    readonly W.TextBlock status=new(){Margin=new Thickness(8)};
    readonly W.ComboBox tab=new(){ItemsSource=new[]{"Impressoras","Histórico","Estoque","Manutenção","Projetos","Registro"},SelectedIndex=0};
    readonly W.DataGrid grid=new(){IsReadOnly=true,AutoGenerateColumns=true,SelectionMode=W.DataGridSelectionMode.Single};
    readonly W.Button login=new(){Content="Conectar"}, save=new(){Content="Aplicar",IsEnabled=false};
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(4)};
    TcpClient? socket;
    SslStream? stream;
    StreamReader? reader;
    bool busy,admin;
    string shown="";
    public NetworkClientWindow()
    {
        Title="EXPOMIX BAMBU • Cliente"; Width=970; Height=680; FontSize=15;
        var panel = new W.DockPanel{Margin=new Thickness(20)};
        Content=panel;
        foreach(var control in new FrameworkElement[]{new W.TextBlock{Text="Usuário"},user,new W.TextBlock{Text="Senha"},password,login,status,tab,new W.TextBlock{Text="Novo saldo em gramas ou peças prontas • para manutenção, selecione a tarefa e clique em Aplicar"},value,save})
        {
            control.Margin=new Thickness(3);
            W.DockPanel.SetDock(control,W.Dock.Top);panel.Children.Add(control);
        }
        panel.Children.Add(grid);
        var preview=new W.Button{Content="Carregar prévia do arquivo selecionado",Visibility=Visibility.Collapsed};
        panel.Children.Insert(panel.Children.Count-1,preview);
        string? model=null;
        string? plate=null;
        void ResetPreview()
        {
            model=null;
            preview.Visibility=(string)tab.SelectedItem=="Histórico"&&grid.SelectedItem!=null?Visibility.Visible:Visibility.Collapsed;
            preview.Content="Carregar prévia do arquivo selecionado";
        }
        grid.SelectionChanged+=(_,_)=>ResetPreview();
        preview.Click+=async (_,_)=>{
            if(busy||grid.SelectedItem is not Row row)return;
            busy=true;
            try
            {
                if(!string.IsNullOrEmpty(model))
                {
                    var path=model;
                    var selectedPlate=plate;
                    var mesh=await Task.Run(()=>Views.ModelPreview.Read(path,selectedPlate));
                    new Views.ModelPreview(mesh){Owner=this}.Show();
                    return;
                }
                preview.Content="Buscando prévia…";
                var data=(await Send(new("Prévia",row.Id))).Rows?.FirstOrDefault();
                if(grid.SelectedItem!=row)return;
                if(data==null){preview.Content="3MF indisponível";return;}
                model=data.Detalhe;
                plate=data.Nome;
                preview.Content="Ver em 3D";
                if(data.Valor.Length>0)
                {
                    using var memory=new MemoryStream(Convert.FromBase64String(data.Valor));
                    var image=new System.Windows.Media.Imaging.BitmapImage();
                    image.BeginInit();image.StreamSource=memory;image.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth=320;image.EndInit();
                    preview.Content=new W.Image{Source=image,Height=120};
                }
                preview.ToolTip=model.Length>0?"Clique para ver em 3D":"Arquivo 3D indisponível na rede";
            }
            catch(Exception ex){ResetPreview();System.Windows.MessageBox.Show(ex.Message,Title);}
            finally{busy=false;}
        };
        grid.AutoGeneratingColumn+=(_,e)=>{if(e.PropertyName=="Id")e.Cancel=true;};
        login.Click+=async (_,_)=>{if(socket!=null) Disconnect("Desconectado");else await Run(true);};
        timer.Tick+=async (_,_)=>await Run();
        tab.SelectionChanged+=async (_,_)=>{grid.ItemsSource=null;value.Clear();await Run();};
        save.Click+=async (_,_)=>{
            if(grid.SelectedItem is Row row && shown==(string)tab.SelectedItem &&
                System.Windows.MessageBox.Show(shown=="Registro"?$"Desfazer {row.Nome} de {row.Valor} ({row.Detalhe})?":$"Confirmar {row.Nome} • {(shown=="Manutenção"?"realizada":value.Text)}?",Title,MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                await Run(false,new(shown+"!",row.Id,value.Text,row.Valor));
        };
        Closed+=(_,_)=>Disconnect("");
    }
    void Disconnect(string message)
    {
        timer.Stop();socket?.Dispose();socket=null;reader=null;stream=null;
        grid.ItemsSource=null;save.IsEnabled=false;status.Text=message;login.Content="Conectar";
    }
    async Task<Reply> Send(Request request)
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(request.Action=="Prévia"?55:15));
        var data=JsonSerializer.SerializeToUtf8Bytes(request);
        await stream!.WriteAsync(BitConverter.GetBytes(data.Length),limit.Token);
        await stream.WriteAsync(data,limit.Token);
        var reply=JsonSerializer.Deserialize<Reply>(await reader!.ReadLineAsync(limit.Token)??throw new IOException("Sessão encerrada."))!;
        if(reply.Error!="")throw new InvalidOperationException(reply.Error);
        return reply;
    }
    async Task Run(bool connect=false,Request? mutation=null)
    {
        if(busy||(!connect&&socket==null))return;
        busy=true;login.IsEnabled=save.IsEnabled=false;
        try
        {
            if(connect)
            {
                status.Text="Localizando a central…";
                var discovery=CentralDiscovery.Default;
                var parts=await Task.Run(discovery.Read).WaitAsync(TimeSpan.FromSeconds(12));
                socket=new();
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
                await socket.ConnectAsync(parts[0],5080,timeout.Token);
                stream=new(socket.GetStream(),false,(_,cert,_,_)=>cert?.GetCertHashString(HashAlgorithmName.SHA256)==parts[1]);
                await stream.AuthenticateAsClientAsync(new(){TargetHost=parts[0]},timeout.Token);
                discovery.Trust(parts[1]);
                reader=new(stream);
                admin=(await Send(new("Login",user.Text.Trim(),password.Password))).Admin;
                password.Clear();login.Content="Desconectar";timer.Start();
            }
            if(mutation!=null){await Send(mutation);value.Clear();}
            shown=(string)tab.SelectedItem;
            var selected=grid.SelectedItem as Row;
            var rows=(await Send(new(shown))).Rows!;
            if(shown!=(string)tab.SelectedItem)return;
            if(grid.ItemsSource is not Row[] old||!old.SequenceEqual(rows))
            {
                grid.ItemsSource=rows;
                if(selected!=null)grid.SelectedItem=rows.FirstOrDefault(x=>x==selected);
            }
            status.Text=$"{(admin?"Admin":"Visualizador")} • Atualizado às {DateTime.Now:T}";
            value.Visibility=shown=="Registro"?Visibility.Collapsed:Visibility.Visible;
            save.Content=shown=="Registro"?(admin?"Desfazer alteração selecionada":"Somente leitura"):"Aplicar";
            save.IsEnabled=shown=="Projetos"||admin&&shown is "Estoque" or "Manutenção" or "Registro";
        }
        catch(InvalidOperationException ex) when(mutation!=null){System.Windows.MessageBox.Show(ex.Message,Title);}
        catch(Exception ex){Disconnect(ex.Message);}
        finally{busy=false;login.IsEnabled=true;}
    }
}
