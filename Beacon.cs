using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

// A single colour-changing beacon, viewed from the front.
public sealed class Beacon : FrameworkElement {
    public LampColor Current { get; private set; }
    static readonly string[] Names={"熄灭","黄色","绿色","红色"};
    static readonly string[] LensColors={"#314C44","#FFD466","#57E6AC","#FF806D"};
    internal static string LensColor(LampColor color){return LensColors[(int)color];}
    static readonly DrawingGroup[] Frames = {
        Make(LampColor.Off), Make(LampColor.Yellow),
        Make(LampColor.Green), Make(LampColor.Red)
    };

    public Beacon() {
        Width=248; Height=232; IsHitTestVisible=false;
        AutomationProperties.SetName(this,"圆柱三色灯 · 熄灭");
    }
    public void ShowColor(LampColor color) {
        if(color==Current)return;
        Current=color;
        AutomationProperties.SetName(this,"圆柱三色灯 · "+Names[(int)color]);
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc) {
        dc.DrawDrawing(Frames[(int)Current]);
    }

    static SolidColorBrush Ink(string hex) {
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }
    static DrawingGroup Make(LampColor color) {
        bool on=color!=LampColor.Off;
        var drawing=new DrawingGroup();
        using(var dc=drawing.Open()){
            dc.PushTransform(new TranslateTransform(124,0));
            var outline=new Pen(Ink("#52766A"),1.4);
            var housing=Ink("#0D231E");
            var light=Ink(LensColor(color));
            // The rim, lens and foot all share the panel's rounded outline.
            var shell=Geometry.Parse("M-46,195 V43 C-46,25 -31,20 0,20 C31,20 46,25 46,43 V195 Z");
            if(on) {
                var tint=light.Color;
                var halo=new RadialGradientBrush(Color.FromArgb(56,tint.R,tint.G,tint.B),
                    Color.FromArgb(0,tint.R,tint.G,tint.B));
                dc.DrawEllipse(halo,null,new Point(0,87),97,94);
            }
            dc.DrawGeometry(housing,outline,shell);
            var rim=Geometry.Parse("M-37,137 V45 C-37,33 -29,29 0,29 C29,29 37,33 37,45 V137 C37,152 -37,152 -37,137 Z");
            dc.DrawGeometry(Ink("#122E26"),new Pen(Ink("#3B5E51"),1.2),rim);
            var lens=Geometry.Parse("M-31,134 V46 C-31,38 -25,35 0,35 C25,35 31,38 31,46 V134 C31,145 -31,145 -31,134 Z");

            // A narrow, continuous halo follows the outline at every DPI.
            if(on){
                const int spread=24;
                for(int i=1;i<=spread;i++){
                    var fade=new SolidColorBrush(light.Color){Opacity=.052*(spread+1-i)/spread};
                    var glow=new Pen(fade,i*2.0);
                    dc.DrawGeometry(null,glow,lens);
                }
            }
            dc.DrawGeometry(light,null,lens);
            var vent=Ink("#34554B");
            for(int i=-2;i<=2;i++)
                dc.DrawRoundedRectangle(vent,null,new Rect(i*7-1.5,164,3,9),1.5,1.5);
            dc.DrawGeometry(housing,outline,Geometry.Parse("M-46,187 Q0,194 46,187 C59,187 65,191 65,198 C65,203 62,206 55,207 Q0,216 -55,207 C-62,206 -65,203 -65,198 C-65,191 -59,187 -46,187 Z"));
            if(on){
                var ray=new Pen(new SolidColorBrush(light.Color){Opacity=.5},2.8){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
                dc.DrawGeometry(null,ray,Geometry.Parse("M62,87 h12 M61,64 l9,-4 M61,110 l9,4 M-62,87 h-12 M-61,64 l-9,-4 M-61,110 l-9,4"));
            }
            dc.Pop();
        }
        drawing.Freeze();
        return drawing;
    }
}
