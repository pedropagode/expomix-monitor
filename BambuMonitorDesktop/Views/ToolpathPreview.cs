using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media.Media3D;

namespace BambuMonitor.Views;

internal static class ToolpathPreview
{
    static readonly ConditionalWeakTable<MeshGeometry3D,object> Paths=new();
    internal static bool IsToolpath(MeshGeometry3D mesh)=>Paths.TryGetValue(mesh,out _);
    internal static MeshGeometry3D Build(Stream input,Dictionary<int,string>? palette=null)
    {
        using var reader=new StreamReader(input);
        palette??=new();
        var lines=new List<(Point3D A,Point3D B,int Tool)>();
        int tool=0,firstFeature=-1;
        bool auxiliary=false,flush=false;
        bool relative=false,relativeE=false,positioned=false;
        double unit=1,extruder=0;
        Point3D point=new();
        while(reader.ReadLine() is string line)
        {
            var s=line.AsSpan().TrimStart();
            if(s.StartsWith(";"))
            {
                var tag=s[1..].Trim().ToString().ToLowerInvariant();
                if(tag.StartsWith("filament_colour ")||tag.StartsWith("filament_color ")||tag.StartsWith("filament_colour:")||tag.StartsWith("filament_color:"))
                    ProjectColors.Parse(tag,palette);
                if(tag.StartsWith("feature:")||tag.StartsWith("type:"))
                {
                    if(firstFeature<0)firstFeature=lines.Count;
                    auxiliary=tag.Contains("tower")||tag.Contains("support")||tag.Contains("brim")||tag.Contains("skirt")||tag.Contains("purge")||tag.Contains("custom")||tag.Contains("wipe")||tag.Contains("prime line");
                }
                if(tag.StartsWith("flush_start"))flush=true;
                if(tag.StartsWith("flush_end"))flush=false;
                continue;
            }
            if(s.StartsWith("T"))
            {
                int end=1;
                while(end<s.Length&&char.IsAsciiDigit(s[end]))end++;
                if(int.TryParse(s[1..end],out int id)&&id<254)tool=id;
                continue;
            }
            if(s.Length<2 || s[0] is not ('G' or 'M'))continue;
            var kind=s[0];
            int i=1;
            while(i<s.Length&&char.IsAsciiDigit(s[i]))i++;
            if(!int.TryParse(s[1..i],out int code))continue;
            if(kind=='M')
            {
                if(code is 82 or 83)relativeE=code==83;
                continue;
            }
            if(code is 90 or 91){relative=code==91;continue;}
            if(code is 20 or 21){unit=code==20?25.4:1;continue;}
            if(code is not (0 or 1 or 2 or 3 or 92))continue;
            var next=point;
            double e=extruder,ox=0,oy=0;
            bool xy=false;
            while(i<s.Length&&s[i]!=';')
            {
                char axis=s[i++];
                if(axis is not ('X' or 'Y' or 'Z' or 'E' or 'I' or 'J'))continue;
                int start=i;
                while(i<s.Length&&(char.IsAsciiDigit(s[i])||s[i] is '.' or '-' or '+'))i++;
                if(!double.TryParse(s[start..i],NumberStyles.Float,CultureInfo.InvariantCulture,out var v)||!double.IsFinite(v))continue;
                v*=unit;
                bool rel=relative&&code!=92;
                switch(axis)
                {
                    case 'X':next.X=rel?point.X+v:v;xy=true;break;
                    case 'Y':next.Y=rel?point.Y+v:v;xy=true;break;
                    case 'Z':next.Z=rel?point.Z+v:v;break;
                    case 'E':e=relativeE&&code!=92?extruder+v:v;break;
                    case 'I':ox=v;break;
                    case 'J':oy=v;break;
                }
            }
            if(positioned&&!auxiliary&&!flush&&code!=92&&e>extruder)
            {
                if(code is 2 or 3 && (ox!=0||oy!=0))
                {
                    var center=point+new Vector3D(ox,oy,0);
                    double radius=Math.Sqrt(ox*ox+oy*oy),angle=Math.Atan2(-oy,-ox);
                    double sweep=Math.Atan2(next.Y-center.Y,next.X-center.X)-angle;
                    if(code==2&&sweep>=0)sweep-=2*Math.PI;
                    if(code==3&&sweep<=0)sweep+=2*Math.PI;
                    int steps=Math.Clamp((int)Math.Ceiling(Math.Abs(sweep)*radius),2,128);
                    var prev=point;
                    for(int j=1;j<=steps;j++)
                    {
                        double t=(double)j/steps,a=angle+sweep*t;
                        var end=j==steps?next:new Point3D(center.X+radius*Math.Cos(a),center.Y+radius*Math.Sin(a),point.Z+t*(next.Z-point.Z));
                        Keep(prev,end);prev=end;
                    }
                }
                else Keep(point,next);
            }
            positioned|=xy;point=next;extruder=e;
        }
        void Keep(Point3D a,Point3D b)
        {
            if(a.X==b.X&&a.Y==b.Y)return;
            if(lines.Count>=5000000)throw new InvalidDataException("Trajetória grande demais para a prévia.");
            lines.Add((a,b,tool));
        }
        if(firstFeature>0&&firstFeature<lines.Count)lines.RemoveRange(0,firstFeature);
        if(lines.Count==0)throw new InvalidDataException("Não foram encontrados movimentos de extrusão para desenhar a peça.");
        var mesh=ProjectColors.Surface(lines,palette);
        Paths.Add(mesh,new object());
        return mesh;
    }
}
