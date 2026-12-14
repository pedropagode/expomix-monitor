using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Media.Media3D;
using M=System.Windows.Media;
using System.Globalization;

namespace BambuMonitor.Views;
internal sealed class ModelPreview:Window
{
    internal static MeshGeometry3D Read(string file,string? plate=null)
    {
        if(file.EndsWith(".gcode",StringComparison.OrdinalIgnoreCase))
        {
            using var input=File.OpenRead(file);
            return ToolpathPreview.Build(input);
        }
        using var package=ZipFile.OpenRead(file);
        var plates=package.Entries.Where(x=>x.Name.EndsWith(".gcode",StringComparison.OrdinalIgnoreCase)).ToArray();
        var selected=plates.FirstOrDefault(x=>x.Name.Equals(Path.GetFileName(plate?.Replace('\\','/')),StringComparison.OrdinalIgnoreCase));
        if(selected==null && plates.Length==1)selected=plates[0];
        var colors=ProjectColors.Read(package,selected?.Name??"");
        if(selected==null || (plates.Length<=1&&colors.Count<2))
        {
            try
            {
                var original=Original(file);
                if(colors.Count==1)
                    ProjectColors.Parts.Add(original,[new(original,(M.Color)M.ColorConverter.ConvertFromString(colors.Values.First()))]);
                return original;
            }
            catch(Exception ex) when(ex is InvalidDataException or InvalidOperationException or System.Xml.XmlException or FormatException or NullReferenceException or IndexOutOfRangeException)
            {
                if(plates.Length==0)throw;
            }
        }
        if(selected==null)throw new InvalidDataException("Há várias mesas no arquivo e a mesa impressa não foi identificada.");
        using var stream=selected.Open();
        return ToolpathPreview.Build(stream,colors);
    }
    static MeshGeometry3D Original(string file)
    {
        const string missing="Este arquivo não contém uma malha 3D. Abra o projeto 3MF original.";
        if(!file.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(missing);
        using var zip=ZipFile.OpenRead(file);
        var parts=zip.Entries.Where(e=>e.FullName.EndsWith(".model",StringComparison.OrdinalIgnoreCase)).ToList();
        var root=parts.FirstOrDefault(e=>e.FullName.Equals("3D/3dmodel.model",StringComparison.OrdinalIgnoreCase))??parts.FirstOrDefault()??throw new InvalidDataException(missing);
        var cache=new Dictionary<ZipArchiveEntry,XElement>();
        long budget=200_000_000;
        XElement Load(ZipArchiveEntry part)
        {
            if(cache.TryGetValue(part,out var doc))return doc;
            if((budget-=part.Length)<0)throw new InvalidDataException("Modelo grande demais para prévia.");
            using var input=part.Open();
            return cache[part]=XElement.Load(input);
        }
        var mesh=new MeshGeometry3D();
        int nodes=0;
        void Add(XElement item,ZipArchiveEntry part,Matrix3D parent,int depth)
        {
            if(depth>32||++nodes>5000||mesh.Positions.Count>1500000)throw new InvalidDataException("Modelo complexo demais para prévia.");
            var path=item.Attributes().FirstOrDefault(a=>a.Name.LocalName=="path")?.Value;
            if(path!=null)
            {
                var target=new Uri(new Uri("https://model/"+part.FullName),path).AbsolutePath.TrimStart('/');
                part=parts.First(x=>x.FullName.Equals(target,StringComparison.OrdinalIgnoreCase));
            }
            if((string?)item.Attribute("transform") is string transform)
            {
                var t=transform.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Select(x=>double.Parse(x,CultureInfo.InvariantCulture)).ToArray();
                parent=new Matrix3D(t[0],t[1],t[2],0,t[3],t[4],t[5],0,t[6],t[7],t[8],0,t[9],t[10],t[11],1)*parent;
            }
            var doc=Load(part);
            var ns=doc.Name.Namespace;
            var obj=doc.Element(ns+"resources")!.Elements(ns+"object").First(x=>(string?)x.Attribute("id")== (string?)item.Attribute("objectid"));
            foreach(var child in obj.Descendants(ns+"component"))Add(child,part,parent,depth+1);
            int offset=mesh.Positions.Count;
            foreach(var v in obj.Descendants(ns+"vertex"))
                mesh.Positions.Add(parent.Transform(new Point3D((double)v.Attribute("x")!,(double)v.Attribute("y")!,(double)v.Attribute("z")!)));
            foreach(var f in obj.Descendants(ns+"triangle"))
                foreach(var k in new[]{"v1","v2","v3"})
                {
                    int index=(int)f.Attribute(k)!;
                    if(index<0||index>=mesh.Positions.Count-offset)throw new InvalidDataException("Malha inválida.");
                    mesh.TriangleIndices.Add(offset+index);
                }
        }
        foreach(var i in Load(root).Descendants().Where(e=>e.Name.LocalName=="item"))Add(i,root,Matrix3D.Identity,0);
        if(mesh.TriangleIndices.Count==0)throw new InvalidDataException(missing);
        mesh.Freeze();
        return mesh;
    }
    internal ModelPreview(MeshGeometry3D mesh)
    {
        Width=820;Height=640;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Title="Prévia 3D   •   Arraste para girar   •   Use a roda para ampliar";
        WindowStyle=WindowStyle.None;
        MinWidth=430;MinHeight=320;
        SetResourceReference(BackgroundProperty,"BgBrush");
        SetResourceReference(ForegroundProperty,"TextPrimaryBrush");
        System.Windows.Shell.WindowChrome.SetWindowChrome(this,new System.Windows.Shell.WindowChrome
        {
            CaptionHeight=48,GlassFrameThickness=new Thickness(0),ResizeBorderThickness=new Thickness(6),
            UseAeroCaptionButtons=false
        });
        if(ToolpathPreview.IsToolpath(mesh))Title="Trajetória 3D aproximada do G-code   •   Arraste para girar   •   Roda para ampliar";
        var view=new System.Windows.Controls.Viewport3D();
        var layout=new System.Windows.Controls.DockPanel();
        var header=new System.Windows.Controls.DockPanel{Height=48,Margin=new Thickness(16,0,8,0)};
        System.Windows.Controls.DockPanel.SetDock(header,System.Windows.Controls.Dock.Top);
        layout.Children.Add(header);
        void Caption(string glyph,string hint,Action action,bool close=false)
        {
            var button=new System.Windows.Controls.Button{Content=glyph,ToolTip=hint,VerticalAlignment=VerticalAlignment.Center};
            button.SetResourceReference(StyleProperty,close?"CaptionCloseButton":"CaptionButton");
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(button,true);
            button.Click+=(_,_)=>action();
            System.Windows.Controls.DockPanel.SetDock(button,System.Windows.Controls.Dock.Right);
            header.Children.Add(button);
        }
        Caption("\uE8BB","Fechar",Close,true);
        Caption("\uE922","Maximizar ou restaurar",()=>WindowState=WindowState==WindowState.Normal?WindowState.Maximized:WindowState.Normal);
        Caption("\uE921","Minimizar",()=>WindowState=WindowState.Minimized);
        header.Children.Add(new System.Windows.Controls.TextBlock{Text=ToolpathPreview.IsToolpath(mesh)?"EXPOMIX   /   Trajetória 3D do G-code":"EXPOMIX   /   Prévia 3D",FontSize=15,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
        var hint=new System.Windows.Controls.TextBlock{Text="Arraste para girar   •   Use a roda para ampliar",HorizontalAlignment=System.Windows.HorizontalAlignment.Center,Margin=new Thickness(10)};
        hint.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,"TextMutedBrush");
        System.Windows.Controls.DockPanel.SetDock(hint,System.Windows.Controls.Dock.Bottom);
        layout.Children.Add(hint);
        var stage=new System.Windows.Controls.Border{Child=view,Background=M.Brushes.Transparent};
        layout.Children.Add(stage);
        Content=layout;
        var model=new Model3DGroup();
        if(!ProjectColors.Parts.TryGetValue(mesh,out var parts))
            parts=[new(mesh,M.Colors.LightGray)];
        foreach(var part in parts)
        {
            var paint=new DiffuseMaterial(new M.SolidColorBrush(part.Color));
            model.Children.Add(new GeometryModel3D(part.Mesh,paint){BackMaterial=paint});
        }
        var b=model.Bounds;
        var size=Math.Max(b.SizeX,Math.Max(b.SizeY,b.SizeZ));
        var cam=new PerspectiveCamera(new(0,0,size*2.6),new(0,0,-1),new(0,1,0),45);
        view.Camera=cam;
        var yaw=new AxisAngleRotation3D(new(0,0,1),30);
        var pitch=new AxisAngleRotation3D(new(1,0,0),-58);
        model.Transform=new Transform3DGroup{Children={new TranslateTransform3D(-b.X-b.SizeX/2,-b.Y-b.SizeY/2,-b.Z-b.SizeZ/2),new RotateTransform3D(yaw),new RotateTransform3D(pitch)}};
        view.Children.Add(new ModelVisual3D{Content=new Model3DGroup{Children={new AmbientLight(M.Color.FromRgb(70,70,70)),new DirectionalLight(M.Colors.White,new(1,-2,-3)),model}}});
        System.Windows.Point last=default;
        stage.MouseLeftButtonDown+=(_,e)=>{last=e.GetPosition(this);CaptureMouse();};
        MouseLeftButtonUp+=(_,_)=>ReleaseMouseCapture();
        MouseMove+=(_,e)=>{if(!IsMouseCaptured)return;var pos=e.GetPosition(this);yaw.Angle+=pos.X-last.X;pitch.Angle+=pos.Y-last.Y;last=pos;};
        MouseWheel+=(_,e)=>cam.FieldOfView=Math.Clamp(cam.FieldOfView*(e.Delta>0?.85:1.18),4,105);
    }
}
