using System;

// All signal processing is in native pixel coordinates. No resizing of the working photo.
namespace FoodPhoto {
    public static class Grid {
        public sealed class Peak {
            public double Frequency, Amplitude, Prominence;
            public int Bands;
            public bool Strong { get { return Amplitude >= .035 && Prominence >= 9 && Bands >= 2; } }
        }
        public sealed class Result {
            public Peak Horizontal, Vertical, Rising, Falling;
            public string Pattern;
            public double Before, After, MeanChange;
            public byte[] Output;
        }
        public static bool Opaque(byte[] rgba) {
            for(int i=3;i<rgba.Length;i+=4) if(rgba[i]!=255) return false;
            return true;
        }
        static int Power2(int n) {
            int p=1;
            while (p<n) p*=2;
            return p;
        }
        // Interleaved complex FFT. The inverse scaling is applied once after both axes.
        sealed class Fft {
            readonly int size;
            readonly int[] reverse;
            readonly double[] cosine, sine;
            public Fft(int n){
                size=n;
                reverse=new int[n]; cosine=new double[n/2]; sine=new double[n/2];
                for(int j=1;j<n;j++) reverse[j]=(reverse[j>>1]>>1) | ((j&1)*(n>>1));
                for(int j=0;j<n/2;j++) {
                    cosine[j]=Math.Cos(2*Math.PI*j/n);
                    sine[j]=Math.Sin(2*Math.PI*j/n);
                }
            }
            public void Run(double[] z,int start,bool inverse){
                for(int j=0;j<size;j++){
                    int t=reverse[j];
                    if(t<=j) continue;
                    int a=start+2*j,b=start+2*t;
                    double u=z[a],v=z[a+1];
                    z[a]=z[b]; z[a+1]=z[b+1]; z[b]=u; z[b+1]=v;
                }
                for(int half=1;half<size;half*=2){
                    int step=size/(2*half);
                    for(int k=0;k<size;k+=2*half){
                        int idx=start+2*k;
                        for(int i=0;i<half;i++){
                            int a=idx+2*i,b=a+2*half;
                            double co=cosine[i*step],si=inverse?sine[i*step]:-sine[i*step];
                            double re=co*z[b]-si*z[b+1],im=co*z[b+1]+si*z[b];
                            z[b]=z[a]-re; z[b+1]=z[a+1]-im;
                            z[a]+=re; z[a+1]+=im;
                        }
                    }
                }
            }
        }
        static double[] Hann(int n) {
            double[] tap=new double[n];
            for(int i=0;i<n;i++) tap[i]=.5-.5*Math.Cos(2*Math.PI*i/(n-1));
            return tap;
        }
        static double Magnitude(double a,double b) { return Math.Sqrt(a*a+b*b); }
        static double At(double[] v,double f) {
            double a=0,b=0;
            for(int i=0;i<v.Length;i++){
                a+=v[i]*Math.Cos(2*Math.PI*f*i);
                b+=v[i]*Math.Sin(2*Math.PI*f*i);
            }
            return Magnitude(a,b);
        }
        // Project in four directions. Require support in distinct areas so that a
        // single row of garnish or a straight plate rim cannot trigger a correction.
        sealed class Projection {
            readonly double[][] band=new double[3][];
            readonly double[] mass=new double[3];
            readonly int length;
            public Projection(int n) {
                length=n;
                for(int k=0;k<3;k++) band[k]=new double[n];
            }
            public void Add(int i,int k,double v,double weight) {
                band[k][i]+=v; mass[k]+=weight;
            }
            public Peak Dominant(int span) {
                int n=Power2(8*length);
                double[] z=new double[2*n];
                double sum=mass[0]+mass[1]+mass[2];
                for(int i=0;i<length;i++) z[2*i]=band[0][i]+band[1][i]+band[2][i];
                new Fft(n).Run(z,0,false);
                int best=n/8;
                double[] spec=new double[n/2+1];
                for(int i=0;i<=n/2;i++){
                    spec[i]=2*Magnitude(z[2*i],z[2*i+1])/sum;
                    if(i>=n/8 && spec[i]>spec[best]) best=i;
                }
                double f=(double)best/n;
                // Local quadratic refinement. Snap only a peak already close to a native bin.
                if(best<n/2){
                    double d=2*spec[best]-spec[best-1]-spec[best+1];
                    if(d>1e-12) f+=(spec[best+1]-spec[best-1])/(2*d*n);
                }
                if(Math.Abs(f*span-Math.Round(f*span))<.06 && f<.5)
                    f=Math.Round(f*span)/span;
                double[] noise=new double[40];
                int m=0;
                for(int j=5;j<=24;j++){
                    int delta=(int)Math.Round((double)n*j/span);
                    noise[m++]=spec[best-delta];
                    int r=best+delta;
                    if(r<=n/2) noise[m++]=spec[r];
                }
                Array.Sort(noise,0,m);
                Peak hit=new Peak();
                hit.Frequency=f;
                hit.Amplitude=spec[best];
                hit.Prominence=hit.Amplitude/Math.Max(1e-6,noise[m/2]);
                for(int k=0;k<3;k++){
                    double a=2*At(band[k],f)/mass[k];
                    if(a>=Math.Max(.018,.30*hit.Amplitude)) hit.Bands++;
                }
                return hit;
            }
        }
        static double[] Residual(byte[] bytes,int w,int h,int stride){
            float[] luma=new float[w*h];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int p=y*stride+3*x;
                luma[y*w+x]=(float)(.114*bytes[p]+.587*bytes[p+1]+.299*bytes[p+2]);
            }
            double[] r=new double[w*h];
            for(int y=1;y<h-1;y++) for(int x=1;x<w-1;x++){
                int i=y*w+x;
                double total=0;
                for(int j=i-w;j<=i+w;j+=w) total+=(double)luma[j-1]+luma[j]+luma[j+1];
                r[i]=luma[i]-total/9;
            }
            return r;
        }
        static Result Scan(double[] r,int w,int h) {
            Projection px=new Projection(w),py=new Projection(h);
            Projection plus=new Projection(w+h-1),minus=new Projection(w+h-1);
            // Sliding 15x15 RMS avoids giving highlights most of the vote.
            double[] energy=new double[w],tx=Hann(w),ty=Hann(h);
            for(int j=0;j<7;j++) for(int i=0;i<w;i++) energy[i]+=r[j*w+i]*r[j*w+i];
            for(int y=0;y<h;y++){
                for(int x=0;x<w;x++){
                    int i=(y+7)*w+x,j=(y-8)*w+x;
                    if(y+7<h) energy[x]+=r[i]*r[i];
                    if(y>=8) energy[x]-=r[j]*r[j];
                }
                double e=0;
                for(int x=0;x<7;x++) e+=energy[x];
                for(int x=0;x<w;x++){
                    if(x+7<w)e+=energy[x+7];
                    if(x>=8)e-=energy[x-8];
                    double weight=tx[x]*ty[y];
                    double v=weight*r[y*w+x]/Math.Sqrt(.2+Math.Max(0,e)/225);
                    px.Add(x,3*y/h,v,weight); py.Add(y,3*x/w,v,weight);
                    plus.Add(x+y,3*y/h,v,weight); minus.Add(x+h-1-y,3*x/w,v,weight);
                }
            }
            Result s=new Result();
            s.Horizontal=px.Dominant(w); s.Vertical=py.Dominant(h);
            s.Rising=minus.Dominant(Math.Max(w,h)); s.Falling=plus.Dominant(Math.Max(w,h));
            s.Pattern="none";
            double tolerance=Math.Max(.005,1.5/Math.Min(w,h));
            if(s.Horizontal.Strong && s.Vertical.Strong &&
               Math.Abs(s.Horizontal.Frequency-s.Vertical.Frequency)<=tolerance)
                s.Pattern="axes";
            else if(s.Rising.Strong && s.Falling.Strong &&
                    Math.Abs(s.Rising.Frequency-s.Falling.Frequency)<=tolerance)
                s.Pattern="diagonal";
            return s;
        }
        // Measure the SAME frequency in both images. Use a local Hann window only for
        // the measurement. The detector always uses the full frame to reject local texture.
        static double Measure(double[] r,int w,int[] box,Result s) {
            bool axes=s.Pattern=="axes";
            double f=axes?s.Horizontal.Frequency:s.Rising.Frequency;
            double g=axes?s.Vertical.Frequency:s.Falling.Frequency;
            int nx=box[2],ny=box[3];
            double[] tx=Hann(nx),ty=Hann(ny);
            double[] a=new double[axes?nx:nx+ny-1], b=new double[axes?ny:nx+ny-1];
            double m=0;
            for(int y=0;y<ny;y++)for(int x=0;x<nx;x++){
                double t=tx[x]*ty[y];
                double v=r[(box[1]+y)*w+box[0]+x]*t;
                a[axes?x:x+ny-1-y]+=v; b[axes?y:x+y]+=v;
                m+=t;
            }
            return 2*Magnitude(At(a,f),At(b,g))/m;
        }
        static void Transform(double[] z,int nx,int ny,Fft rows,Fft cols,bool inverse) {
            for(int j=0;j<ny;j++)rows.Run(z,2*nx*j,inverse);
            // Transpose short strips for rectangular images without a second full-size plane.
            int width=32;
            double[] strip=new double[2*ny*width];
            for(int x=0;x<nx;x+=width) {
                for(int y=0;y<ny;y++)for(int k=0;k<width;k++){
                    int i=2*(y*nx+x+k),j=2*(k*ny+y);
                    strip[j]=z[i]; strip[j+1]=z[i+1];
                }
                for(int k=0;k<width;k++) cols.Run(strip,2*ny*k,inverse);
                for(int y=0;y<ny;y++)for(int k=0;k<width;k++){
                    int i=2*(y*nx+x+k),j=2*(k*ny+y);
                    z[i]=strip[j]; z[i+1]=strip[j+1];
                }
            }
        }
        static int Mirror(int i,int n) {
            if(i<0) return -1-i;
            if(i>=n) return 2*n-1-i;
            return i;
        }
        static double Pass(double x,double y,double start,double stop) {
            double d=x*x+y*y;
            if(d>=stop*stop)return 1;
            if(d<=start*start)return 0;
            double t=(Math.Sqrt(d)-start)/(stop-start);
            return t*t*t*(10+t*(-15+6*t));
        }
        static double Response(double x,double y, Result s, bool family) {
            if(s.Pattern=="diagonal") {
                double d=(s.Rising.Frequency+s.Falling.Frequency)*.5;
                return Pass(x-d,y-d,.002,.012);
            }
            // Coordinates are multiples of the measured fundamental, not fixed pixel indices.
            x/=s.Horizontal.Frequency; y/=s.Vertical.Frequency;
            if(y>x){ double t=x; x=y; y=t; }
            if(!family) return Pass(x-1,y,.005,.035);
            // The wider stop and secondary bands are specific to the near-Nyquist
            // family with an independently confirmed diagonal half-frequency.
            // Calibrated width ratios. The integer scale is only a denominator;
            // x==1 and y==1 still denote the peaks measured in the current photo.
            const double scale=624.0;
            double a=Pass(x-1,y,5/scale,46/scale)*Pass(x-1,y-1,4/scale,21/scale);
            a*=Pass(x-.5,y-.5,3/scale,22/scale)*Pass(x-.5,y,2/scale,13/scale);
            a*=Pass(x-.75,y,3/scale,18/scale)*Pass(x-.75,y-.75,2/scale,11/scale);
            a*=Pass(x-.25,y-.25,1.5/scale,9/scale);
            a*=Pass(x-1,y-.5,2/scale,12/scale)*Pass(x-.75,y-.5,2/scale,11/scale);
            return a;
        }
        static bool HalfBand(Peak p,double baseFreq) {
            return p.Strong && Math.Abs(p.Frequency-baseFreq*.5)<.003;
        }
        static byte[] Correct(byte[] src,int w,int h,int pitch,Result s) {
            int nx=Math.Min(4096,Power2(w+64)),ny=Math.Min(4096,Power2(h+64));
            int left=(nx-w)/2,top=(ny-h)/2;
            double[] z=new double[2*nx*ny];
            double[] gain=new double[nx*ny];
            byte[] dst=(byte[])src.Clone();
            Fft rows=new Fft(nx),cols=new Fft(ny);
            double q=.5*(s.Horizontal.Frequency+s.Vertical.Frequency);
            bool family=q>.48 && (HalfBand(s.Rising,q) || HalfBand(s.Falling,q));
            for(int y=0;y<ny;y++) for(int x=0;x<nx;x++)
                gain[y*nx+x]=Response((double)Math.Min(x,nx-x)/nx,(double)Math.Min(y,ny-y)/ny,s,family);
            double change=0;
            for(int channel=0;channel<3;channel++) {
                for(int y=0;y<ny;y++) {
                    int b=Mirror(y-top,h)*pitch+channel;
                    for(int x=0;x<nx;x++) {
                        int k=2*(y*nx+x);
                        z[k]=src[b+3*Mirror(x-left,w)]; z[k+1]=0;
                    }
                }
                Transform(z,nx,ny,rows,cols,false);
                for(int k=0;k<gain.Length;k++){ z[2*k]*=gain[k]; z[2*k+1]*=gain[k]; }
                Transform(z,nx,ny,rows,cols,true);
                // Shared thresholds keep neutral pixels neutral and avoid reintroducing weak grids.
                Random quantize=new Random(627);
                for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                    double value=z[2*((y+top)*nx+x+left)]/(nx*ny);
                    int i=y*pitch+3*x+channel;
                    dst[i]=(byte)Math.Max(0,Math.Min(255,Math.Floor(value+quantize.NextDouble())));
                    change+=Math.Abs(dst[i]-src[i]);
                }
            }
            s.MeanChange=change/(3.0*w*h);
            return dst;
        }
        static bool JpegBand(Peak p) {
            return Math.Abs(8*p.Frequency-Math.Round(8*p.Frequency))<.004;
        }
        public static Result Run(byte[] src,int w,int h,int pitch,int[] box,bool process,bool jpeg){
            if(w<256 || h<256 || w>4096 || h>4096 || pitch<3*w || src.Length!=h*pitch)
                throw new ArgumentException("Expected an opaque 8-bit photo, each side 256..4096 px.");
            if(box.Length!=4 || box[0]<0 || box[1]<0 || box[2]<32 || box[3]<32 ||
               box[0]>w-box[2] || box[1]>h-box[3])
                throw new ArgumentException("Use a region within the photo, at least 32 x 32.");
            double[] residual=Residual(src,w,h,pitch);
            Result s=Scan(residual,w,h);
            if(s.Pattern=="none") return s;
            s.Before=Measure(residual,w,box,s);
            bool suspect=s.Pattern=="axes" ? JpegBand(s.Horizontal) && JpegBand(s.Vertical)
                                         : JpegBand(s.Rising) && JpegBand(s.Falling);
            if(jpeg && suspect) {
                s.Pattern="jpeg_overlap_"+s.Pattern;
                return s;
            }
            if(process){
                s.Output=Correct(src,w,h,pitch,s);
                s.After=Measure(Residual(s.Output,w,h,pitch),w,box,s);
            }
            return s;
        }
    }
}
