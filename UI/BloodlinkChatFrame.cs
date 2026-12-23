using UnityEngine;
using UnityEngine.UI;
namespace ULTRAKILL.Bloodlink.UI
{
    // Mesh geometry keeps the terminal corners sharp at any canvas scale.
    internal sealed class BloodlinkChatFrame : MaskableGraphic
    {
        internal Color Fill, Border;
        internal float Thickness = 2, Corner = 8;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear(); var r = rectTransform.rect;
            float t = Mathf.Clamp(Thickness,0,Mathf.Min(r.width,r.height)*.25f);
            var outer = Points(r,Corner); var inner = Points(new Rect(r.x+t,r.y+t,r.width-2*t,r.height-2*t),Mathf.Max(0,Corner-t*.5f));
            for(int i=0;i<8;i++) mesh.AddVert(outer[i],Border,Vector2.zero);
            for(int i=0;i<8;i++) mesh.AddVert(inner[i],Border,Vector2.zero);
            if(t>0) for(int i=0;i<8;i++) { int n=(i+1)%8; mesh.AddTriangle(i,n,8+n); mesh.AddTriangle(i,8+n,8+i); }
            mesh.AddVert(r.center,Fill,Vector2.zero);
            for(int i=0;i<8;i++) mesh.AddVert(inner[i],Fill,Vector2.zero);
            for(int i=0;i<8;i++) mesh.AddTriangle(16,17+i,17+(i+1)%8);
        }
        private static Vector2[] Points(Rect r,float cut)
        {
            float c=Mathf.Min(cut,Mathf.Min(r.width,r.height)*.5f);
            return new[] {new Vector2(r.xMin+c,r.yMin),new Vector2(r.xMax-c,r.yMin),new Vector2(r.xMax,r.yMin+c),new Vector2(r.xMax,r.yMax-c),new Vector2(r.xMax-c,r.yMax),new Vector2(r.xMin+c,r.yMax),new Vector2(r.xMin,r.yMax-c),new Vector2(r.xMin,r.yMin+c)};
        }
    }
}
