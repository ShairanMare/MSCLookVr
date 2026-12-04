// SPDX-License-Identifier: GPL-3.0-only
// Pure C# math: no Unity runtime needed for the coordinate/projection tests.
using System;
using System.Runtime.InteropServices;

namespace MSCLookVR
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Matrix34
    {
        public float m00, m01, m02, m03;
        public float m10, m11, m12, m13;
        public float m20, m21, m22, m23;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Matrix44
    {
        public float m00,m01,m02,m03;
        public float m10,m11,m12,m13;
        public float m20,m21,m22,m23;
        public float m30,m31,m32,m33;
        public float[] Rows()
        {
            return new float[] {m00,m01,m02,m03,m10,m11,m12,m13,m20,m21,m22,m23,m30,m31,m32,m33};
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EyeInfo
    {
        public Matrix34 eyeToHead;
        public float left, right, top, bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PoseInfo { public Matrix34 head; public int valid; }

    public struct V3
    {
        public float x, y, z;
        public V3(float a, float b, float c) { x = a; y = b; z = c; }
        public static V3 operator +(V3 a, V3 b) { return new V3(a.x+b.x, a.y+b.y, a.z+b.z); }
        public static V3 operator -(V3 a, V3 b) { return new V3(a.x-b.x, a.y-b.y, a.z-b.z); }
    }

    public struct Q4
    {
        public float x, y, z, w;
        public Q4(float a, float b, float c, float d) { x=a; y=b; z=c; w=d; }
        public static Q4 Identity { get { return new Q4(0,0,0,1); } }
        public Q4 Inverse { get { return new Q4(-x,-y,-z,w); } }
        public static Q4 operator *(Q4 a, Q4 b)
        {
            return new Q4(a.w*b.x+a.x*b.w+a.y*b.z-a.z*b.y,
                          a.w*b.y-a.x*b.z+a.y*b.w+a.z*b.x,
                          a.w*b.z+a.x*b.y-a.y*b.x+a.z*b.w,
                          a.w*b.w-a.x*b.x-a.y*b.y-a.z*b.z);
        }
        public V3 Rotate(V3 v)
        {
            Q4 result = this * new Q4(v.x,v.y,v.z,0) * Inverse;
            return new V3(result.x,result.y,result.z);
        }
    }

    public static class VrMath
    {
        public static V3 Position(Matrix34 m) { return new V3(m.m03, m.m13, -m.m23); }

        public static Q4 Rotation(Matrix34 m)
        {
            // S * OpenVR * S, S = diag(1,1,-1): right-handed -> Unity.
            float a=m.m00, b=m.m01, c=-m.m02;
            float d=m.m10, e=m.m11, f=-m.m12;
            float g=-m.m20, h=-m.m21, i=m.m22;
            float trace=a+e+i, s;
            Q4 q;
            if (trace > 0) {
                s=(float)Math.Sqrt(trace+1)*2;
                q=new Q4((h-f)/s,(c-g)/s,(d-b)/s,s/4);
            } else if (a > e && a > i) {
                s=(float)Math.Sqrt(1+a-e-i)*2;
                q=new Q4(s/4,(b+d)/s,(c+g)/s,(h-f)/s);
            } else if (e > i) {
                s=(float)Math.Sqrt(1+e-a-i)*2;
                q=new Q4((b+d)/s,s/4,(f+h)/s,(c-g)/s);
            } else {
                s=(float)Math.Sqrt(1+i-a-e)*2;
                q=new Q4((c+g)/s,(f+h)/s,s/4,(d-b)/s);
            }
            float length=(float)Math.Sqrt(q.x*q.x+q.y*q.y+q.z*q.z+q.w*q.w);
            return length > 0.00001f ? new Q4(q.x/length,q.y/length,q.z/length,q.w/length) : Q4.Identity;
        }

        public static Q4 YawOnly(Q4 rotation)
        {
            V3 forward=rotation.Rotate(new V3(0,0,1));
            // Looking straight up/down has no stable heading.
            if (forward.x*forward.x + forward.z*forward.z < 0.000001f) return Q4.Identity;
            double angle=Math.Atan2(forward.x,forward.z)*0.5;
            return new Q4(0,(float)Math.Sin(angle),0,(float)Math.Cos(angle));
        }

        public static float[] ProjectionFromRuntime(Matrix44 runtime, float near, float far)
        {
            if (!Finite(near) || !Finite(far) || near<=0 || far<=near)
                throw new ArgumentException("Invalid camera clip distances.");
            float[] m=runtime.Rows();
            foreach (float value in m) if (!Finite(value)) throw new ArgumentException("Non-finite SteamVR projection.");
            if (m[0]<=0 || m[5]<=0 || Math.Abs(m[12])>0.0001f || Math.Abs(m[13])>0.0001f ||
                Math.Abs(m[14]+1)>0.0001f || Math.Abs(m[15])>0.0001f)
                throw new ArgumentException("Unexpected SteamVR projection convention.");
            // Preserve the runtime's exact focal scales, skew and lens offsets.
            // Do NOT reconstruct Y from GetProjectionRaw's misleading top/bottom
            // names. Normalize only depth to Unity Camera's OpenGL clip range;
            // Unity will do its own GPU/RenderTexture conversion.
            m[8]=m[9]=0;
            m[10]=-(far+near)/(far-near);
            m[11]=-2*far*near/(far-near);
            return m;
        }

        public static float[] ViewFromPose(V3 position,Q4 rotation)
        {
            float length=(float)Math.Sqrt(rotation.x*rotation.x+rotation.y*rotation.y+rotation.z*rotation.z+rotation.w*rotation.w);
            if (!Finite(length) || length<0.00001f || !Finite(position.x) || !Finite(position.y) || !Finite(position.z))
                throw new ArgumentException("Invalid eye pose.");
            float x=rotation.x/length,y=rotation.y/length,z=rotation.z/length,w=rotation.w/length;
            // Unity world -> OpenGL camera: Z reflection * inverse rigid pose.
            float[] m=new float[16];
            m[0]=1-2*(y*y+z*z); m[1]=2*(x*y+z*w); m[2]=2*(x*z-y*w);
            m[4]=2*(x*y-z*w); m[5]=1-2*(x*x+z*z); m[6]=2*(y*z+x*w);
            m[8]=-2*(x*z+y*w); m[9]=-2*(y*z-x*w); m[10]=-(1-2*(x*x+y*y));
            m[3]=-(m[0]*position.x+m[1]*position.y+m[2]*position.z);
            m[7]=-(m[4]*position.x+m[5]*position.y+m[6]*position.z);
            m[11]=-(m[8]*position.x+m[9]*position.y+m[10]*position.z);
            m[15]=1;
            return m;
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
