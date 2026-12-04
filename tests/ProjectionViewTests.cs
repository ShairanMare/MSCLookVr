// SPDX-License-Identifier: GPL-3.0-only
using System;
using MSCLookVR;

internal static class ProjectionViewTests
{
    public static void Register(Action<string,Action> run)
    {
        run("Runtime lens scales, skew and offsets are copied without reconstruction or transposition",delegate {
            Matrix44 sdk=Fixture();sdk.m01=0.02f;sdk.m10=-0.03f;
            float[] result=VrMath.ProjectionFromRuntime(sdk,0.1f,100);
            float[] original=sdk.Rows();
            for(int i=0;i<8;i++)Near(original[i],result[i]);
        });
        run("Both signs of the runtime vertical lens offset survive unchanged",delegate {
            foreach(float offset in new float[]{-0.135f,0.135f}) {
                Matrix44 sdk=Fixture();sdk.m12=offset;
                float[] result=VrMath.ProjectionFromRuntime(sdk,0.1f,100);
                Near(offset,result[6]);Near(-offset,Project(result,new V3(0,0,-2)).y);
            }
        });
        run("Depth conversion leaves all image-space calibration unchanged",delegate {
            Matrix44 sdk=Fixture();sdk.m22=-1.001f;sdk.m23=-0.1001f;
            float[] result=VrMath.ProjectionFromRuntime(sdk,0.1f,100);
            Near(sdk.m00,result[0]);Near(sdk.m11,result[5]);Near(sdk.m02,result[2]);Near(sdk.m12,result[6]);
            Near(-1,Project(result,new V3(0,0,-0.1f)).z);Near(1,Project(result,new V3(0,0,-100)).z);
        });
        run("Explicit camera view places its eye at the origin with forward along negative Z",delegate {
            V3 p=new V3(100,2,-30);float[] view=VrMath.ViewFromPose(p,Q4.Identity);
            Near(new V3(0,0,0),Transform(view,p));
            Near(new V3(1,2,-3),Transform(view,p+new V3(1,2,3)));
        });
        run("Optical axis remains at the same calibrated pixel across yaw, pitch and roll",delegate {
            Matrix44 sdk=Fixture();float[] projection=VrMath.ProjectionFromRuntime(sdk,0.1f,100);
            V3 position=new V3(100,2,200);
            foreach(int yaw in new int[]{-80,-40,0,40,80})foreach(int pitch in new int[]{-40,0,40})foreach(int roll in new int[]{-20,0,20}) {
                Q4 rotation=Axis(0,1,0,yaw)*Axis(1,0,0,pitch)*Axis(0,0,1,roll);
                float[] view=VrMath.ViewFromPose(position,rotation);
                V3 world=position+rotation.Rotate(new V3(0,0,4));
                V3 image=Project(projection,Transform(view,world));
                Near(-sdk.m02,image.x);Near(-sdk.m12,image.y);
            }
        });
        run("Off-axis headset rays retain their projected positions after head rotation",delegate {
            Matrix44 sdk=Fixture();float[] projection=VrMath.ProjectionFromRuntime(sdk,0.1f,100);
            V3 position=new V3(-30,1.5f,24);
            foreach(int yaw in new int[]{-90,-30,0,30,90})foreach(float nx in new float[]{-0.75f,0,0.75f})foreach(float ny in new float[]{-0.75f,0,0.75f}) {
                Q4 rotation=Axis(0,1,0,yaw)*Axis(1,0,0,-20);
                V3 ray=new V3((nx+sdk.m02)/sdk.m00,(ny+sdk.m12)/sdk.m11,1);
                V3 world=position+rotation.Rotate(new V3(ray.x*3,ray.y*3,3));
                V3 image=Project(projection,Transform(VrMath.ViewFromPose(position,rotation),world));
                Near(nx,image.x);Near(ny,image.y);
            }
        });
        run("Rigid view normalizes quaternions and rejects invalid poses",delegate {
            Q4 q=Axis(0,1,0,70);V3 p=new V3(1,2,3);
            float[] a=VrMath.ViewFromPose(p,q),b=VrMath.ViewFromPose(p,new Q4(q.x*3,q.y*3,q.z*3,q.w*3));
            for(int i=0;i<16;i++)Near(a[i],b[i]);
            Throws(delegate {VrMath.ViewFromPose(p,new Q4());});
            Throws(delegate {VrMath.ViewFromPose(new V3(float.NaN,0,0),q);});
        });
        run("Non-finite or incompatible runtime projections are rejected",delegate {
            Matrix44 sdk=Fixture();sdk.m11=float.NaN;
            Throws(delegate {VrMath.ProjectionFromRuntime(sdk,0.1f,100);});
            sdk=Fixture();sdk.m32=1;
            Throws(delegate {VrMath.ProjectionFromRuntime(sdk,0.1f,100);});
            sdk=Fixture();
            Throws(delegate {VrMath.ProjectionFromRuntime(sdk,float.NaN,100);});
            Throws(delegate {VrMath.ProjectionFromRuntime(sdk,0.1f,float.PositiveInfinity);});
        });
    }
    private static Matrix44 Fixture()
    {
        Matrix44 m=new Matrix44();m.m00=1.15f;m.m11=0.94f;m.m02=-0.09f;m.m12=0.135f;m.m32=-1;return m;
    }
    private static Q4 Axis(float x,float y,float z,double degrees)
    {double a=degrees*Math.PI/360;return new Q4(x*(float)Math.Sin(a),y*(float)Math.Sin(a),z*(float)Math.Sin(a),(float)Math.Cos(a));}
    private static V3 Transform(float[] m,V3 p)
    {return new V3(m[0]*p.x+m[1]*p.y+m[2]*p.z+m[3],m[4]*p.x+m[5]*p.y+m[6]*p.z+m[7],m[8]*p.x+m[9]*p.y+m[10]*p.z+m[11]);}
    private static V3 Project(float[] m,V3 p)
    {V3 clip=Transform(m,p);float w=m[12]*p.x+m[13]*p.y+m[14]*p.z+m[15];return new V3(clip.x/w,clip.y/w,clip.z/w);}
    private static void Near(float a,float b){if(float.IsNaN(b)||Math.Abs(a-b)>0.0002f)throw new Exception("Expected "+a+", got "+b);}
    private static void Near(V3 a,V3 b){Near(a.x,b.x);Near(a.y,b.y);Near(a.z,b.z);}
    private static void Throws(Action action){try{action();}catch(ArgumentException){return;}throw new Exception("Expected argument validation");}
}
