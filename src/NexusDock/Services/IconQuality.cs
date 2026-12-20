using System;
using System.Collections.Generic;

namespace NexusDock.Services
{
    internal static class IconQuality
    {
        // Reject gradients, shadows and translucent details before tracing. Estimate
        // the ink from opaque pixels, then check the antialiased edge against it.
        internal static bool Ink(byte[] p, out (byte R, byte G, byte B) ink)
        {
            ink = default;
            int n=0, clear=0, partial=0, r=0, g=0, b=0;
            for (int i=0; i<p.Length; i+=4)
            {
                int a=p[i+3];
                if (a<8) clear++;
                else if (a<248) partial++;
                else { n++; r+=p[i+2]*255/a; g+=p[i+1]*255/a; b+=p[i]*255/a; }
            }
            if (n<16 || clear<p.Length/20 || partial>n) return false;
            r/=n; g/=n; b/=n;
            for (int i=0; i<p.Length; i+=4)
            {
                int a=p[i+3];
                if (a<8) continue;
                if (Math.Abs(p[i]-b*a/255)>4 || Math.Abs(p[i+1]-g*a/255)>4 ||
                    Math.Abs(p[i+2]-r*a/255)>4) return false;
            }
            ink=((byte)r,(byte)g,(byte)b);
            return true;
        }

        // March the 50% alpha contour. Shared edges have a single integer ID,
        // so holes and separate islands close without floating point comparisons.
        internal static List<List<(double X,double Y)>> Trace(byte[] p, int side)
        {
            int stride=side+2;
            int Alpha(int x,int y) => x<=0 || y<=0 || x>side || y>side ? 0 : p[4*((y-1)*side+x-1)+3];
            var links=new Dictionary<int,List<int>>();
            void Join(int a,int b)
            {
                if (!links.TryGetValue(a,out var one)) links[a]=one=new(2);
                if (!links.TryGetValue(b,out var two)) links[b]=two=new(2);
                one.Add(b); two.Add(a);
            }
            for (int y=0;y<=side;y++)
            for (int x=0;x<=side;x++)
            {
                int t=2*(y*stride+x), l=t+1, r=t+3, b=t+2*stride;
                int mask=(Alpha(x,y)>>7) | ((Alpha(x+1,y)>>7)<<1) |
                    ((Alpha(x+1,y+1)>>7)<<2) | ((Alpha(x,y+1)>>7)<<3);
                switch(mask)
                {
                    case 1: case 14: Join(l,t); break;
                    case 2: case 13: Join(t,r); break;
                    case 3: case 12: Join(l,r); break;
                    case 4: case 11: Join(r,b); break;
                    case 5: Join(l,t); Join(r,b); break;
                    case 6: case 9: Join(t,b); break;
                    case 7: case 8: Join(l,b); break;
                    case 10: Join(t,r); Join(l,b); break;
                }
                if (links.Count>2048) return null;
            }
            var result=new List<List<(double,double)>>();
            var visited=new HashSet<int>();
            foreach (int start in links.Keys)
            {
                if (visited.Contains(start)) continue;
                var loop=new List<(double,double)>();
                int prev=-1, id=start;
                do
                {
                    if (!visited.Add(id) || links[id].Count!=2) return null;
                    int x=(id/2)%stride, y=(id/2)/stride, dy=id%2, dx=1-dy;
                    int a=Alpha(x,y);
                    double f=(127.5-a)/(Alpha(x+dx,y+dy)-a);
                    loop.Add((x-.5+dx*f,y-.5+dy*f));
                    var pair=links[id];
                    (prev,id)=(id,pair[0]==prev ? pair[1] : pair[0]);
                } while (id!=start);
                if (loop.Count<6 || result.Count>=32) return null;
                result.Add(loop);
            }
            return result.Count==0 ? null : result;
        }

        // Local contrast limited by nearby colors, with coverage kept independent.
        internal static byte[] Sharpen(byte[] src,int size,int strength)
        {
            if (strength<=0) return src;
            var dst=(byte[])src.Clone();
            double gain=Math.Clamp(strength,0,100)*.018;
            for(int y=1;y<size-1;y++)
            for(int x=1;x<size-1;x++)
            {
                int i=4*(y*size+x);
                if(src[i+3]==0) continue;
                for(int k=3;k>=0;k--)
                {
                    int j=i+k, v=src[j], a=src[j-4], b=src[j+4], c=src[j-4*size], d=src[j+4*size];
                    int lo=Math.Min(Math.Min(a,b),Math.Min(c,d)), hi=Math.Max(Math.Max(a,b),Math.Max(c,d));
                    double horizontal=1.0/(8+Math.Abs(a-b)), vertical=1.0/(8+Math.Abs(c-d));
                    double detail=v-((a+b)*horizontal+(c+d)*vertical)/(2*(horizontal+vertical));
                    double limit=Math.Min(24,Math.Max(hi,v)-Math.Min(lo,v));
                    double delta=Math.Clamp(detail*gain,-limit,limit);
                    dst[j]=(byte)Math.Clamp((int)Math.Round(v+delta),0,k==3?255:dst[i+3]);
                }
            }
            return dst;
        }
    }
}
