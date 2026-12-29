using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
static class PaintKit{
 public static GraphicsPath Round(RectangleF r,float s){
  var p=new GraphicsPath();float d=2*s;
  p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
  p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
 }
 public static void Box(Graphics g,RectangleF r,float radius,Color color){
  g.SmoothingMode=SmoothingMode.AntiAlias;
  using(var p=Round(r,radius))using(var b=new SolidBrush(color))g.FillPath(b,p);
 }
}
class Chip:Button {
 public bool active;
 public Chip(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;DoubleBuffered=true;UseVisualStyleBackColor=false;}
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;g.Clear(Parent.BackColor);
  bool hover=Enabled&&ClientRectangle.Contains(PointToClient(Cursor.Position));
  Color bg=active?Color.FromArgb(83,43,46):BackColor;
  if(hover)bg=ControlPaint.Light(bg,.13f);
  if(!Enabled&&!active)bg=Color.FromArgb(31,33,40);
  var rect=new RectangleF(1,1,Width-2,Height-2);
  PaintKit.Box(g,rect,Height*.20f,bg);
  if(active||Focused)using(var p=PaintKit.Round(rect,Height*.20f))using(var pen=new Pen(active?Color.Coral:Color.White,1.4f))g.DrawPath(pen,p);
  var fg=active?Color.FromArgb(255,157,130):Enabled?ForeColor:Color.FromArgb(132,137,152);
  TextRenderer.DrawText(g,Text,Font,ClientRectangle,fg,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
 }
}
class Switch:CheckBox {
 public Switch(){DoubleBuffered=true;SetStyle(ControlStyles.UserPaint,true);}
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;g.Clear(Parent.BackColor);float s=Height/44f;
  bool hover=Enabled&&ClientRectangle.Contains(PointToClient(Cursor.Position));
  PaintKit.Box(g,new RectangleF(0,0,Width,Height),9*s,hover?Color.FromArgb(53,55,65):Color.FromArgb(35,37,46));
  PaintKit.Box(g,new RectangleF(Width-46*s,13*s,34*s,18*s),9*s,Checked?Color.FromArgb(255,105,79):Color.FromArgb(79,83,98));
  g.FillEllipse(Brushes.White,Width-(Checked?28:44)*s,15*s,14*s,14*s);
  TextRenderer.DrawText(g,Text,Font,new Rectangle((int)(10*s),0,Width-(int)(55*s),Height),Enabled?Color.White:Color.Silver,TextFormatFlags.Left|TextFormatFlags.VerticalCenter);
  if(Focused)ControlPaint.DrawFocusRectangle(g,new Rectangle(4,4,Width-8,Height-8));
 }
}

