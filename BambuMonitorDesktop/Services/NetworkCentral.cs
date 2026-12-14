using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Windows;

namespace BambuMonitor.Services;

internal record Request(string Action,string Key="",string Value="",string Before="");
internal record Row(string Id,string Nome,string Valor,string Detalhe);
internal record Reply(string Error,bool Admin=false,Row[]? Rows=null);

internal sealed class NetworkCentral(AccountSession accounts, AppWorkspaceStore store,
 ProjectTrackingService projects, LoggingService log, ChangeJournal journal, JobAnalysisService analysis) : IDisposable
{
    TcpListener listener = new(IPAddress.Any,5080);
    readonly SemaphoreSlim slots = new(16);
    readonly CancellationTokenSource stop = new();
    X509Certificate2? cert;
    int failures;
    DateTime retry;
    public string Start(CentralDiscovery? test=null)
    {
        if(test!=null) listener=new(IPAddress.Loopback,0);
        var discovery=test??CentralDiscovery.Default;
        cert=discovery.Identity();
        listener.Start();
        _ = Task.Run(Listen);
        if(test==null) _=Task.Run(Mirror);
        var hash=cert.GetCertHashString(HashAlgorithmName.SHA256);
        if(test!=null)test.Publish("127.0.0.1",hash);
        else _=Task.Run(()=>discovery.Announce(hash,log,stop.Token));
        return hash;
    }
    internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    internal void ExportLog(string folder)
    {
        var data=JsonSerializer.SerializeToUtf8Bytes(journal.Recent(),new JsonSerializerOptions{WriteIndented=true});
        Directory.CreateDirectory(folder);
        var path=Path.Combine(folder,"Atividades.json");
        if(File.Exists(path) && new FileInfo(path).Length==data.Length && File.ReadAllBytes(path).SequenceEqual(data))return;
        var tmp=path+"."+Guid.NewGuid().ToString("N");
        try { File.WriteAllBytes(tmp,data); File.Move(tmp,path,true); }
        finally { if(File.Exists(tmp))File.Delete(tmp); }
    }
    async Task Mirror()
    {
        bool failed=false;
        while(!stop.IsCancellationRequested)
        {
            try { ExportLog(Path.Combine(Path.GetDirectoryName(SharedPrintArchive.DefaultRoot)!,"Logs")); failed=false; }
            catch(Exception ex){if(!failed)log.Warn("Log compartilhado",ex.Message);failed=true;}
            await Task.Delay(5000,stop.Token);
        }
    }
    async Task Listen()
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var socket = await listener.AcceptTcpClientAsync(stop.Token);
                if (!slots.Wait(0)) { socket.Dispose(); continue; }
                _ = Serve(socket);
            }
            catch(Exception ex) { if (!stop.IsCancellationRequested) log.Warn("Rede",ex.Message); break; }
        }
    }
    async Task Serve(TcpClient socket)
    {
        using var client = socket;
        try
        {
            using var tls = new SslStream(socket.GetStream());
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await tls.AuthenticateAsServerAsync(new(){ServerCertificate=cert},timeout.Token);
            var dispatcher = System.Windows.Application.Current.Dispatcher;
            LocalAccount? account = null;
            var bytes = new byte[4096];
            while (!stop.IsCancellationRequested)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                var size = new byte[4];
                await tls.ReadExactlyAsync(size,timeout.Token);
                int n = BitConverter.ToInt32(size);
                if (n < 1 || n > bytes.Length) break;
                await tls.ReadExactlyAsync(bytes.AsMemory(0,n),timeout.Token);
                var req = JsonSerializer.Deserialize<Request>(bytes.AsSpan(0,n))!;
                Reply result;
                if (account == null)
                {
                    var candidate = await dispatcher.InvokeAsync(()=> DateTime.UtcNow < retry ? null : accounts.FindRemote(req.Key));
                    if (req.Action!="Login" || candidate==null || !AccountSession.VerifyRemote(candidate,req.Value))
                    {
                        await dispatcher.InvokeAsync(()=>{if (++failures>=5){retry=DateTime.UtcNow.AddSeconds(15); failures=0;}});
                        log.Audit("Rede","Login recusado");
                        result = new("Acesso recusado. Confira a conta e aguarde 15 segundos.");
                    }
                    else
                    {
                        account=candidate;
                        log.Audit("Rede",account.Username+" entrou pela rede");
                        result=new("",account.IsAdmin);
                    }
                }
                else if(req.Action=="Prévia")
                {
                    var info=await dispatcher.InvokeAsync(()=>accounts.AsRemote(account,()=>{
                        var job=store.Jobs.Single(j=>j.Id==req.Key);
                        return (job,a:analysis.TryGet(job),printer:store.Printers.FirstOrDefault(p=>p.Id==job.PrinterId));
                    }));
                    result=new("",false,[]);
                    var file=info.a?.LocalFilePath;
                    if(info.a!=null && info.a.PrinterId==info.job.PrinterId &&
                       (string.IsNullOrEmpty(info.a.JobId)||info.a.JobId==info.job.Id) &&
                       File.Exists(file)&&file.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase))
                    {
                        var photo=await analysis.PreviewFor(info.job,info.a,info.printer);
                        var path=SharedPrintArchive.Publish(file,info.job.PrinterId,log);
                        var encoded=File.Exists(photo)&&new FileInfo(photo).Length<4000000?Convert.ToBase64String(File.ReadAllBytes(photo)):"";
                        result=new("",false,[new(req.Key,info.a.PlateFileName??"",encoded,path==file?"":path)]);
                    }
                }
                else result = await dispatcher.InvokeAsync(()=>accounts.AsRemote(account,()=>Execute(req)));
                await tls.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(result),timeout.Token);
                await tls.WriteAsync(new byte[]{10},timeout.Token);
                if(account==null) break;
            }
        }
        catch(Exception ex) { if(ex is not EndOfStreamException) { Console.Error.WriteLine(ex); log.Warn("Rede",ex.Message); } }
        finally { slots.Release(); }
    }
    Reply Execute(Request r)
    {
        Row[]? rows = r.Action switch
        {
            "Registro" => journal.Recent().Select(c=>new Row(c.Id,c.Action,c.Actor,
                $"{c.At:G} • "+(c.Reversed?"Desfeita "+c.ReversedBy:"Registrada"))).ToArray(),
            "Impressoras" => store.Printers.Select(p=>new Row(p.Id,p.Name,p.StatusLabel,"")).ToArray(),
            "Histórico" => store.Jobs.Select(j=>new Row(j.Id,j.JobName,$"{j.FilamentGrams:N2} g • {j.TotalCostBrl:C}",$"{j.PrinterName} • {j.StartedAt:g} • {j.Outcome}")).ToArray(),
            "Estoque" => store.Filaments.Select(f=>new Row(f.Id,f.Material+" "+f.ColorName,f.RemainingGrams.ToString("R"),$"{f.PricePerKg:C}/kg")).ToArray(),
            "Manutenção" => store.MaintenanceTasks.Select(m=>new Row(m.Id,m.Title,m.LastExecutedAt?.ToString("O")??"Pendente",m.PrinterName)).ToArray(),
            "Projetos" => projects.Projects.SelectMany(p=>p.Lots.Select(l=>new Row(p.Id+"|"+l.Id,p.Name+" • "+l.Name,l.Ready.ToString(),"Peças prontas"))).ToArray(),
            _=>null
        };
        if(rows!=null) return new("",accounts.IsAdmin,rows);
        const string conflict="Registro alterado. Atualize e tente de novo.";
        if(r.Action=="Projetos!")
        {
            var pair=projects.Projects.SelectMany(p=>p.Lots.Select(l=>(p,l))).Single(x=>x.p.Id+"|"+x.l.Id==r.Key);
            if(pair.l.Ready.ToString()!=r.Before || !int.TryParse(r.Value,out var count)||count<0||count>1000000) return new(conflict);
            projects.Adjust(pair.p,pair.l,count-pair.l.Ready,"Rede");
        }
        else if (!accounts.IsAdmin) return new("Apenas Admin.");
        else if(r.Action=="Registro!")
        {
            try
            {
                var targets=journal.Undo(r.Key,true);
                if(targets.Contains("store:projects"))projects.ReloadFromDatabase();
                store.ReloadAllCollections(preservePrinters:true);
                return new("");
            }
            catch(InvalidOperationException ex){return new(ex.Message);}
        }
        else if(r.Action=="Estoque!")
        {
            var f=store.Filaments.Single(x=>x.Id==r.Key);
            if(f.RemainingGrams.ToString("R")!=r.Before) return new(conflict);
            if(!double.TryParse(r.Value.Replace(',','.'),System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.InvariantCulture,out var g)||!double.IsFinite(g)||g<0) return new("Gramas inválidas.");
            f.RemainingGrams=g;
            store.SaveFilament(f);
        }
        else if(r.Action=="Manutenção!")
        {
            var m=store.MaintenanceTasks.Single(x=>x.Id==r.Key);
            if((m.LastExecutedAt?.ToString("O")??"Pendente")!=r.Before) return new(conflict);
            store.MarkMaintenanceDone(m);
        }
        else return new("Ação inválida.");
        accounts.Audit($"Rede {r.Action} {r.Key} de {r.Before} para {r.Value}");
        return new("");
    }
    public void Dispose(){stop.Cancel(); listener.Stop(); cert?.Dispose();}
}
