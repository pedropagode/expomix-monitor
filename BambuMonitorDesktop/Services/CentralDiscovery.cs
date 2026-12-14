using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace BambuMonitor.Services;

internal sealed class CentralDiscovery(string folder,string local)
{
    internal static CentralDiscovery Default => new(
        Path.GetDirectoryName(SharedPrintArchive.DefaultRoot)!,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BambuMonitor","Rede"));
    string FileName => Path.Combine(folder,"central.txt");
    string Pin => Path.Combine(local,"confiavel.txt");
    internal bool IsCentral(string? testAddress=null)
    {
        using var guard=new Mutex(false,@"Local\ExpomixElection");
        try { if(!guard.WaitOne(TimeSpan.FromSeconds(20))) throw new TimeoutException("Outra abertura em andamento."); }
        catch(AbandonedMutexException) { }
        try
        {
            Directory.CreateDirectory(folder);
            string[]? current=null;
            try { current=Read(); }
            catch(FileNotFoundException) when (!File.Exists(FileName)) { }
            if(current!=null && !File.Exists(Path.Combine(local,"central.dpapi"))) return false;
            if(current==null && File.Exists(Pin))
                throw new IOException("Cadastro da central indisponível. Abra o aplicativo no PC original.");
            using var cert=Identity();
            var hash=cert.GetCertHashString(HashAlgorithmName.SHA256);
            if(current!=null && current[1]!=hash)return false;
            var host=testAddress??LocalAddress();
            if(current==null)
            {
                var tmp=FileName+"."+Guid.NewGuid().ToString("N");
                File.WriteAllText(tmp,host+"#"+hash);
                try { File.Move(tmp,FileName,false); }
                catch(IOException) when(File.Exists(FileName))
                {
                    File.Delete(tmp);
                    return Read()[1]==hash;
                }
            }
            else Publish(host,hash);
            return true;
        }
        finally { guard.ReleaseMutex(); }
    }
    static string LocalAddress()
    {
        using var udp=new UdpClient();
        udp.Connect(new Uri(SharedPrintArchive.DefaultRoot).Host,445);
        return ((IPEndPoint)udp.Client.LocalEndPoint!).Address.ToString();
    }
    internal X509Certificate2 Identity()
    {
        Directory.CreateDirectory(local);
        var file=Path.Combine(local,"central.dpapi");
        if(!File.Exists(file))
        {
            using var key=RSA.Create(2048);
            using var cert=new CertificateRequest("CN=EXPOMIX",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddYears(10));
            var tmp=file+Guid.NewGuid().ToString("N");
            File.WriteAllBytes(tmp,ProtectedData.Protect(cert.Export(X509ContentType.Pfx),null,DataProtectionScope.CurrentUser));
            File.Move(tmp,file);
        }
        return X509CertificateLoader.LoadPkcs12(ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser),null,X509KeyStorageFlags.UserKeySet);
    }
    internal void Publish(string host,string hash)
    {
        Directory.CreateDirectory(folder);
        var address=host+"#"+hash;
        var exists=File.Exists(FileName);
        if(exists)
        {
            var old=File.ReadAllText(FileName);
            if(old==address)return;
            if(!old.EndsWith("#"+hash,StringComparison.Ordinal))throw new InvalidOperationException("Outra central já está registrada na pasta.");
        }
        var temp=FileName+"."+Guid.NewGuid().ToString("N");
        File.WriteAllText(temp,address);
        File.Move(temp,FileName,exists);
    }
    internal async Task Announce(string hash,LoggingService log,CancellationToken token)
    {
        bool failed=false;
        while(!token.IsCancellationRequested)
        {
            try
            {
                Publish(LocalAddress(),hash);
                failed=false;
            }
            catch(Exception ex)
            {
                if(!failed)log.Warn("Central",ex.Message);
                failed=true;
            }
            await Task.Delay(15000,token);
        }
    }
    internal string[] Read()
    {
        var parts=File.ReadAllText(FileName).Trim().Split('#');
        if(parts.Length!=2||!IPAddress.TryParse(parts[0],out _)||parts[1].Length!=64||
            !parts[1].All(Uri.IsHexDigit))throw new IOException("Cadastro da central inválido.");
        if(File.Exists(Pin)&&File.ReadAllText(Pin)!=parts[1])throw new IOException("Identidade da central alterada. Consulte o administrador.");
        return parts;
    }
    internal void Trust(string hash)
    {
        Directory.CreateDirectory(local);
        if(!File.Exists(Pin))
        {
            using var writer=new StreamWriter(new FileStream(Pin,FileMode.CreateNew,FileAccess.Write));
            writer.Write(hash);
        }
        else if(File.ReadAllText(Pin)!=hash)throw new IOException("Central diferente da cadastrada.");
    }
}
