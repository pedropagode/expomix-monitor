#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using System.Net.Sockets;
using System.Net.Security;
using System.IO;
using System.Text.Json;
using System.Security.Cryptography;
namespace BambuMonitor.Services;

internal static class NetworkCheck
{
    public static async Task Run(IServiceProvider sp)
    {
        var store=sp.GetRequiredService<AppWorkspaceStore>();
        var secret=Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable("EXPOMIX_INITIAL_PASSWORD",secret);
        await store.InitializeAsync();
        var accounts=sp.GetRequiredService<AccountSession>();
        accounts.Initialize();
        var roll=new Models.FilamentRollModel{RemainingGrams=100};
        store.SaveFilament(roll);
        var root=System.IO.Directory.CreateTempSubdirectory().FullName;
        var stamp=DateTime.UtcNow;
        if(JobAnalysisService.Nearest(stamp,[("A",stamp.AddMinutes(-2)),("B",stamp.AddSeconds(9))])!="B"||
            JobAnalysisService.Nearest(stamp,[("C",stamp.AddHours(2))])!=null)throw new Exception("Horário");
        var model=Path.Combine(root,"amostra.3mf");
        using(var zip=System.IO.Compression.ZipFile.Open(model,System.IO.Compression.ZipArchiveMode.Create))
        {
            using(var w=new StreamWriter(zip.CreateEntry("3D/3dmodel.model").Open()))
                w.Write("<model xmlns:p='urn:test'><resources><object id='1'><components><component p:path='/3D/Objects/a.model' objectid='2' transform='1 0 0 0 1 0 0 0 1 10 0 0'/></components></object></resources><build><item objectid='1'/></build></model>");
            using(var w=new StreamWriter(zip.CreateEntry("3D/Objects/a.model").Open()))
                w.Write("<model><resources><object id='2'><mesh><vertices><vertex x='0' y='0' z='0'/><vertex x='1' y='0' z='0'/><vertex x='0' y='1' z='0'/></vertices><triangles><triangle v1='0' v2='1' v3='2'/></triangles></mesh></object></resources></model>");
        }
        var mesh=Views.ModelPreview.Read(model);
        var sliced=Path.Combine(root,"sliced.gcode.3mf");
        using(var zip=System.IO.Compression.ZipFile.Open(sliced,System.IO.Compression.ZipArchiveMode.Create))
        {
            using var writer=new StreamWriter(zip.CreateEntry("Metadata/plate_1.gcode").Open());
            writer.Write("G90\nM83\nG0 X5 Y5 Z0.2\nG1 X15 E1\nG91\nG1 Y10 E1\nG1 X100 E-1\nG0 Y100");
        }
        var trace=Views.ModelPreview.Read(sliced);
        if(!Views.ToolpathPreview.IsToolpath(trace)||trace.TriangleIndices.Count<24||trace.Bounds.SizeX>11)
            throw new Exception("Prévia fatiada incorreta");
        using(var sample=new MemoryStream(System.Text.Encoding.UTF8.GetBytes("; filament_colour = #FF0000;#0000FF\nM83\nG0 X0 Y0\n; FEATURE: Outer wall\nT0\nG1 X10 E1\nT1\nG1 Y10 E1\n; FEATURE: Prime tower\nG1 X200 E1")))
        {
            var surface=Views.ToolpathPreview.Build(sample);
            var pieces=Views.ProjectColors.Parts.GetValue(surface,_=>[]);
            if(pieces.Count!=2||!pieces.Any(p=>p.Color.R==255)||!pieces.Any(p=>p.Color.B==255)||pieces.Any(p=>p.Mesh.Bounds.SizeX>12))
                throw new Exception("Cores ou torre incorretas");
        }
        if(mesh.Bounds.X!=10||mesh.TriangleIndices.Count!=3)throw new Exception("Geometria");
        var discovery=new CentralDiscovery(root,root);
        var other=new CentralDiscovery(root,System.IO.Path.Combine(root,"outro"));
        if(!discovery.IsCentral("127.0.0.1") || other.IsCentral("127.0.0.2") ||
           !discovery.IsCentral("127.0.0.3") || discovery.Read()[0]!="127.0.0.3" ||
           other.IsCentral("127.0.0.2")) throw new InvalidOperationException("Eleição incorreta");
        sp.GetRequiredService<NetworkCentral>().Start(discovery);
        var pin=discovery.Read()[1];
        discovery.Trust(pin);
        using var reloaded=discovery.Identity();
        if(reloaded.GetCertHashString(HashAlgorithmName.SHA256)!=discovery.Read()[1])throw new InvalidOperationException();
        async Task<SslStream> Open()
        {
            var tcp=new TcpClient();
            await tcp.ConnectAsync("127.0.0.1",sp.GetRequiredService<NetworkCentral>().Port);
            var tls=new SslStream(tcp.GetStream(),false,(_,c,_,_)=>c?.GetCertHashString(HashAlgorithmName.SHA256)==pin);
            await tls.AuthenticateAsClientAsync("localhost");
            return tls;
        }
        async Task<Reply> Send(SslStream tls, Request req,bool valid=true)
        {
            var bytes=JsonSerializer.SerializeToUtf8Bytes(req);
            await tls.WriteAsync(BitConverter.GetBytes(bytes.Length));
            await tls.WriteAsync(bytes);
            var response=JsonSerializer.Deserialize<Reply>((await new StreamReader(tls,leaveOpen:true).ReadLineAsync())!)!;
            if((response.Error=="")!=valid)throw new InvalidOperationException(req.Action);
            return response;
        }
        using var a=await Open();
        using var b=await Open();
        if(!accounts.Authenticate("EXPOMIX",secret,true,out _))throw new Exception();
        accounts.SaveAccount("Guest",secret,false,false);
        accounts.SignOut();
        await Send(a,new("Login","EXPOMIX",secret));
        await Send(b,new("Login","Guest",secret));
        var edit=new Request("Estoque!",roll.Id,"50","100");
        await Send(b,edit,false);
        await Send(a,edit);
        await Send(a,edit with {Value="10"},false);
        if((await Send(b,new("Estoque"))).Rows!.Single().Valor!="50"||accounts.Current!=null)throw new InvalidOperationException();
        var entry=(await Send(b,new("Registro"))).Rows!.First();
        if(entry.Valor!="EXPOMIX")throw new InvalidOperationException("Autor incorreto");
        var undo=new Request("Registro!",entry.Id);
        await Send(b,undo,false);
        await Send(a,undo);
        await Send(a,undo,false);
        if((await Send(b,new("Estoque"))).Rows!.Single().Valor!="100")throw new InvalidOperationException("Saldo incorreto");
        sp.GetRequiredService<NetworkCentral>().ExportLog(root);
        var audit=JsonSerializer.Deserialize<RecordedChange[]>(File.ReadAllText(Path.Combine(root,"Atividades.json")))!.First();
        if(!audit.Reversed||audit.ReversedBy!="EXPOMIX")throw new InvalidOperationException("Auditoria incorreta");
    }
}
#endif
