using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
class MakeIcon {
    public static void Main(){
        using(var outp=new BinaryWriter(File.Create("logo.ico"))){
            outp.Write((ushort)0);outp.Write((ushort)1);outp.Write((ushort)1);outp.Write((byte)0);outp.Write((byte)0);outp.Write((byte)0);outp.Write((byte)0);outp.Write((ushort)1);outp.Write((ushort)32);
            using(var image=new Bitmap(256,256))
            using(var gfx=Graphics.FromImage(image))
            using(var ms=new MemoryStream()){
                gfx.SmoothingMode=SmoothingMode.AntiAlias;
                var path=new GraphicsPath();
                for(int i=0;i<4;i++)path.AddArc(new[]{9,123,123,9}[i],new[]{9,9,123,123}[i],124,124,180+i*90,90);
                path.CloseFigure();
                using(var gradient=new LinearGradientBrush(new Rectangle(0,0,256,256),Color.FromArgb(35,87,71),Color.FromArgb(11,43,37),60f))gfx.FillPath(gradient,path);
                int i2=0;foreach(Color c in new[]{Color.Salmon,Color.FromArgb(255,208,86),Color.MediumSpringGreen})
                    using(var solid=new SolidBrush(c))gfx.FillEllipse(solid,39+63*i2++,102,52,52);
                image.Save(ms,System.Drawing.Imaging.ImageFormat.Png);
                outp.Write((int)ms.Length);outp.Write(22);outp.Write(ms.ToArray());
            }
        }
    }
}
