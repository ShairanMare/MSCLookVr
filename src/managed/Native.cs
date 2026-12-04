// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Runtime.InteropServices;

namespace MSCLookVR
{
    internal static class Native
    {
        private const string Dll = "MSCLookVRNative";
        public const int RenderEvent = 0x4d534301;
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern int MSCVR_GetAbiVersion();
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern int MSCVR_Start();
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern void MSCVR_Stop();
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] private static extern IntPtr MSCVR_LastError();
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] private static extern IntPtr MSCVR_GetGraphicsInfo();
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern int MSCVR_GetEyeInfo(int eye, out EyeInfo info);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern int MSCVR_GetEyeProjection(int eye, float near, float far, out Matrix44 projection);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern int MSCVR_GetRecommendedSize(out int width, out int height);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern int MSCVR_SetEyeTextures(IntPtr left, IntPtr right, int linear, int flip);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern int MSCVR_SetHudTexture(IntPtr texture, int flip);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern int MSCVR_BeginFrame(out PoseInfo pose);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern int MSCVR_QueueFrame(int hudVisible, ref Matrix34 trackingRenderPose, int discontinuity);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern int MSCVR_GetRenderCallbacks();
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern int MSCVR_GetOverlayError();
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)] public static extern int MSCVR_GetSubmissionStatus(out int left, out int right, out uint focusPid, out uint gamePid);
        public static string LastError()
        {
            IntPtr p=MSCVR_LastError();
            return p==IntPtr.Zero ? "Unknown native error" : Marshal.PtrToStringAnsi(p);
        }
        public static void Check(int code)
        {
            if (code != 0) {
                string details=GraphicsInfo();
                throw new InvalidOperationException(LastError()+" (code "+code+")"+
                    (string.IsNullOrEmpty(details) ? "" : " | "+details));
            }
        }
        public static string GraphicsInfo()
        {
            IntPtr p=MSCVR_GetGraphicsInfo();
            return p==IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(p);
        }
    }
}
