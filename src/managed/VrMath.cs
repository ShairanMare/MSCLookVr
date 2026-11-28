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

        public static float[] Projection(EyeInfo eye, float near, float far)
        {
            if (near <= 0 || far <= near || eye.right <= eye.left || eye.bottom <= eye.top)
                throw new ArgumentException("Invalid headset projection or camera clip distances.");
            // Unity Camera.projectionMatrix expects an OpenGL-style projection.
            // Unity performs the D3D clip-space conversion when rendering.
            float[] m=new float[16];
            m[0]=2/(eye.right-eye.left);
            m[2]=(eye.right+eye.left)/(eye.right-eye.left);
            m[5]=2/(eye.bottom-eye.top);
            m[6]=-(eye.top+eye.bottom)/(eye.bottom-eye.top);
            m[10]=-(far+near)/(far-near);
            m[11]=-2*far*near/(far-near);
            m[14]=-1;
            return m;
        }
    }
}
