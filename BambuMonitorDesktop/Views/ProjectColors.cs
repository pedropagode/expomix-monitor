using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Media.Media3D;
using System.Xml.Linq;
using M=System.Windows.Media;

namespace BambuMonitor.Views;
internal static class ProjectColors
{
    internal record Part(MeshGeometry3D Mesh,M.Color Color);
    internal static readonly ConditionalWeakTable<MeshGeometry3D,List<Part>> Parts=new();
    internal static void Parse(string text,Dictionary<int,string> colors)
    {
        int index=0;
        foreach(Match m in Regex.Matches(text,"#[0-9a-fA-F]{6}"))colors.TryAdd(index++,m.Value);
    }
    internal static Dictionary<int,string> Read(ZipArchive zip,string name)
    {
        var colors=new Dictionary<int,string>();
        var slice=zip.GetEntry("Metadata/slice_info.config");
        if(slice!=null && slice.Length<8000000)
        {
            try
            {
                using var data=slice.Open();
                var plates=XDocument.Load(data).Descendants("plate").ToArray();
                var number=Regex.Match(name,@"\d+").Value;
                var plate=plates.Length==1?plates[0]:plates.FirstOrDefault(p=>p.Elements("metadata").Any(m=>(string?)m.Attribute("key")=="index"&&(string?)m.Attribute("value")==number));
                if(plate!=null)
                    foreach(var f in plate.Descendants("filament"))
                        if(int.TryParse((string?)f.Attribute("id"),out var id)&&(string?)f.Attribute("color") is string color&&Regex.IsMatch(color,"^#[0-9a-fA-F]{6}"))
                            colors[id-1]=color[..7];
            }
            catch(System.Xml.XmlException){}
        }
        var config=zip.GetEntry("Metadata/project_settings.config");
        if(config!=null&&config.Length<8000000)
        {
            using var reader=new StreamReader(config.Open());
            Parse(Regex.Match(reader.ReadToEnd(),"\"filament_colou?r\"\\s*:\\s*\\[[^\\]]+\\]").Value,colors);
        }
        return colors;
    }
    internal static MeshGeometry3D Surface(List<(Point3D A,Point3D B,int Tool)> lines,Dictionary<int,string> colors)
    {
        var bounds=Rect3D.Empty;
        foreach(var (a,b,_) in lines){bounds.Union(a);bounds.Union(b);}
        double step=Math.Max(.16,Math.Max(bounds.SizeX,Math.Max(bounds.SizeY,bounds.SizeZ))/280);
        int nx=(int)Math.Ceiling(bounds.SizeX/step)+10,ny=(int)Math.Ceiling(bounds.SizeY/step)+10,nz=(int)Math.Ceiling(bounds.SizeZ/step)+10;
        int layer=nx*ny;
        var voxels=new byte[layer*nz];
        // Sample every deposited line. Fill the width of the bead and bridge adjacent layers.
        foreach(var (a,b,tool) in lines)
        {
            var d=b-a;
            int count=Math.Max(1,(int)Math.Ceiling(d.Length*2/step));
            for(int i=0;i<=count;i++)
            {
                var p=a+d*((double)i/count);
                int x=4+(int)((p.X-bounds.X)/step),y=4+(int)((p.Y-bounds.Y)/step),z=4+(int)((p.Z-bounds.Z)/step);
                int k=x+y*nx+z*layer;
                byte c=(byte)(tool+1);
                voxels[k]=c;
                voxels[k-layer]=c;
                if(step<.39)
                {
                    voxels[k+1]=voxels[k-1]=voxels[k+nx]=voxels[k-nx]=c;
                }
            }
        }
        var meshes=new Dictionary<byte,MeshGeometry3D>();
        var indices=new Dictionary<(int,byte),int>();
        var corners=new[]{0,-1,-nx,-nx-1,-layer,-layer-1,-layer-nx,-layer-nx-1};
        int Vertex(int k,byte c,MeshGeometry3D mesh)
        {
            if(indices.TryGetValue((k,c),out var id))return id;
            if(indices.Count>1800000)throw new InvalidDataException("Superfície muito complexa.");
            double x=k%nx,y=k%layer/nx,z=k/layer;
            double dx=0,dy=0,dz=0;
            int n=0;
            for(int j=0;j<8;j++)
            {
                if(voxels[k+corners[j]]==0)continue;
                dx+=(j&1)==0?.5:-.5;dy+=(j&2)==0?.5:-.5;dz+=(j&4)==0?.5:-.5;n++;
            }
            id=mesh.Positions.Count;
            mesh.Positions.Add(new((x+.8*dx/n)*step,(y+.8*dy/n)*step,(z+.8*dz/n)*step));
            indices[(k,c)]=id;
            return id;
        }
        void Face(int k,int u,int v,byte c,MeshGeometry3D mesh)
        {
            int a=Vertex(k,c,mesh),b=Vertex(k+u,c,mesh),d=Vertex(k+v,c,mesh),e=Vertex(k+u+v,c,mesh);
            var t=mesh.TriangleIndices;
            t.Add(a);t.Add(b);t.Add(e);t.Add(a);t.Add(e);t.Add(d);
        }
        for(int k=layer;k<voxels.Length-layer;k++)
        {
            byte c=voxels[k];
            if(c==0)continue;
            if(!meshes.TryGetValue(c,out var mesh))meshes[c]=mesh=new();
            if(voxels[k-1]==0)Face(k,layer,nx,c,mesh);
            if(voxels[k+1]==0)Face(k+1,nx,layer,c,mesh);
            if(voxels[k-nx]==0)Face(k,1,layer,c,mesh);
            if(voxels[k+nx]==0)Face(k+nx,layer,1,c,mesh);
            if(voxels[k-layer]==0)Face(k,nx,1,c,mesh);
            if(voxels[k+layer]==0)Face(k+layer,1,nx,c,mesh);
        }
        var parts=new List<Part>();
        foreach(var (id,m) in meshes)
        {
            if(m.Positions.Count==0)continue;
            m.Freeze();
            var hex=colors.GetValueOrDefault(id-1,colors.Count==1?colors.Values.First():"#B2BAC5");
            parts.Add(new(m,(M.Color)M.ColorConverter.ConvertFromString(hex)));
        }
        var primary=parts.OrderByDescending(p=>p.Mesh.Positions.Count).First().Mesh;
        Parts.Add(primary,parts);
        return primary;
    }
}
