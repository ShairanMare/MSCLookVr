// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections;
using System.IO;
using MSCLoader;
using UnityEngine;

namespace MSCLookVR
{
    public sealed class VrDriver : MonoBehaviour
    {
        private string folder;
        private Config config=new Config();
        private bool vrActive, nativeStarted, panel, calibrated, pendingRecenter, firstFrame;
        private Camera source;
        private float nextCameraSearch;
        private readonly Camera[] eyes=new Camera[2];
        private readonly RenderTexture[] targets=new RenderTexture[2];
        private readonly EyeInfo[] eyeInfo=new EyeInfo[2];
        private readonly Matrix4x4[] projections=new Matrix4x4[2];
        private float projectionNear=-1, projectionFar=-1;
        private Texture2D panelTexture;
        private float nextPanelCapture, messageUntil;
        private string message="";
        private V3 referencePosition;
        private Q4 inverseReferenceYaw=Q4.Identity, lastHeadRotation=Q4.Identity;
        private V3 lastHeadPosition;
        private GameObject aimDot;
        private Renderer aimRenderer;
        private Material aimMaterial;
        private bool performanceChanged, oldBackground;
        private int oldVsync, oldFrameRate;

        public void Initialize(string assetsFolder)
        {
            folder=assetsFolder;
            try { config=Config.Load(folder); }
            catch (Exception ex) { Log("Config error: "+ex.Message,true); }
            Log("Ready. Load your save, connect Quest 3 through Steam Link, then press "+config.ToggleKey+". Unity "+Application.unityVersion+"; "+SystemInfo.graphicsDeviceVersion+"; "+SystemInfo.graphicsDeviceName,false);
        }

        private IEnumerator Start()
        {
            WaitForEndOfFrame end=new WaitForEndOfFrame();
            while (true) {
                yield return end;
                if (!vrActive) continue;
                try { RenderFrame(); }
                catch (Exception ex) {
                    Log("VR stopped: "+ex.Message+" | "+ex.GetType().Name,true);
                    StopVR(false);
                }
            }
        }

        private void Update()
        {
            if (Input.GetKeyDown(config.ToggleKey)) {
                if (vrActive) StopVR(true); else StartVR();
            }
            if (!vrActive) return;
            if (Input.GetKeyDown(config.PanelKey)) {
                panel=!panel;
                nextPanelCapture=0;
                Notify("Desktop panel "+(panel ? "on" : "off"));
            }
            if (Input.GetKeyDown(config.RecenterKey)) {
                pendingRecenter=true;
                Notify("Recentering on the next valid headset pose");
            }
        }

        private void StartVR()
        {
            try {
                config=Config.Load(folder);
                if (Application.platform!=RuntimePlatform.WindowsPlayer || IntPtr.Size!=8)
                    throw new NotSupportedException("This build requires 64-bit Windows My Summer Car.");
                string graphics=SystemInfo.graphicsDeviceVersion;
                if (graphics.IndexOf("Direct3D 11",StringComparison.OrdinalIgnoreCase)<0 &&
                    graphics.IndexOf("Direct3D11",StringComparison.OrdinalIgnoreCase)<0)
                    throw new NotSupportedException("Use the Steam launch option -force-d3d11, then restart MSC. Current renderer: "+graphics);
                source=FindSource();
                if (source==null) throw new InvalidOperationException("No active perspective game camera found. Load a save first; CameraName can be set in MSCLookVR.ini.");
                if (Native.MSCVR_GetAbiVersion()!=2)
                    throw new InvalidOperationException("Native and managed mod versions do not match. Reinstall both mod DLLs.");
                Native.Check(Native.MSCVR_Start());
                nativeStarted=true;
                int width,height;
                Native.Check(Native.MSCVR_GetRecommendedSize(out width,out height));
                if (width<16 || height<16) throw new InvalidOperationException("SteamVR reported an invalid eye resolution.");
                float scale=config.ResolutionScale;
                scale=Math.Min(scale,(float)config.MaxEyeDimension/Math.Max(width,height));
                width=Math.Max(64,(int)(width*scale)); height=Math.Max(64,(int)(height*scale));
                for (int i=0;i<2;i++) {
                    Native.Check(Native.MSCVR_GetEyeInfo(i,out eyeInfo[i]));
                    targets[i]=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
                    targets[i].name="MSC Look VR "+(i==0 ? "left" : "right");
                    targets[i].hideFlags=HideFlags.HideAndDontSave;
                    targets[i].antiAliasing=1;
                    targets[i].filterMode=FilterMode.Bilinear;
                    targets[i].wrapMode=TextureWrapMode.Clamp;
                    if (!targets[i].Create()) throw new InvalidOperationException("Could not create a VR render texture.");
                    GameObject eye=new GameObject(targets[i].name+" camera");
                    eye.hideFlags=HideFlags.HideAndDontSave;
                    eye.transform.parent=transform;
                    eyes[i]=eye.AddComponent<Camera>();
                    eyes[i].enabled=false;
                }
                Native.Check(Native.MSCVR_SetEyeTextures(targets[0].GetNativeTexturePtr(),targets[1].GetNativeTexturePtr(),
                    QualitySettings.activeColorSpace==ColorSpace.Linear ? 1 : 0, config.FlipEyes ? 1 : 0));
                oldVsync=QualitySettings.vSyncCount; oldFrameRate=Application.targetFrameRate; oldBackground=Application.runInBackground;
                performanceChanged=true;
                QualitySettings.vSyncCount=0; Application.targetFrameRate=-1; Application.runInBackground=true;
                panel=config.PanelOnStart;
                nextPanelCapture=0;
                calibrated=false; pendingRecenter=true; firstFrame=true;
                lastHeadRotation=Q4.Identity; lastHeadPosition=new V3(0,0,0);
                projectionNear=-1; projectionFar=-1;
                if (config.AimDot) CreateAimDot();
                vrActive=true;
                Log("VR initialized: "+width+" x "+height+" per eye; camera "+CameraPath(source)+". Awaiting the first stereo submit. "+config.PanelKey+" panel; "+config.RecenterKey+" recenter.",false);
            } catch (DllNotFoundException) {
                Log("Native plugin missing. Copy MSCLookVRNative.dll and MSCLookVR_openvr_api.dll into mysummercar_Data/Plugins, then restart MSC.",true);
                StopVR(false);
            } catch (Exception ex) {
                Log("Could not start VR: "+ex.Message,true);
                StopVR(false);
            }
        }

        private void RenderFrame()
        {
            Camera current=FindSource();
            if (current==null) throw new InvalidOperationException("The game camera is unavailable. VR can be enabled again after the save finishes loading.");
            if (current!=source) {
                source=current; projectionNear=-1;
                Log("Camera changed to "+CameraPath(source),false);
            }
            PoseInfo pose;
            Native.Check(Native.MSCVR_BeginFrame(out pose));
            if (firstFrame && Native.MSCVR_GetRenderCallbacks()>0) {
                firstFrame=false;
                Log("Render-thread stereo submission confirmed.",false);
                Log(Native.GraphicsInfo(),false);
                int overlayError=Native.MSCVR_GetOverlayError();
                if (overlayError!=0) Log("SteamVR desktop panel error "+overlayError+"; the stereo world view can continue.",true);
            }
            if (pose.valid!=0) {
                Q4 rawRotation=VrMath.Rotation(pose.head);
                V3 rawPosition=VrMath.Position(pose.head);
                if (!calibrated || pendingRecenter) {
                    inverseReferenceYaw=VrMath.YawOnly(rawRotation).Inverse;
                    referencePosition=rawPosition;
                    calibrated=true; pendingRecenter=false;
                }
                lastHeadRotation=inverseReferenceYaw*rawRotation;
                lastHeadPosition=inverseReferenceYaw.Rotate(rawPosition-referencePosition);
            }
            if (panel) {
                try { CapturePanel(); }
                catch (Exception ex) {
                    panel=false;
                    Log("Desktop panel disabled: "+ex.Message,true);
                }
            }
            UpdateProjection();
            Quaternion headRotation=ToUnity(lastHeadRotation);
            Vector3 offset=config.TrackPosition ? Vector3.ClampMagnitude(ToUnity(lastHeadPosition),config.MaxLeanMeters) : Vector3.zero;
            Vector3 basePosition=source.transform.position;
            Quaternion baseRotation=source.transform.rotation;
            UpdateAimDot();
            if (aimRenderer!=null) aimRenderer.enabled=true;
            try {
                for (int i=0;i<2;i++) {
                    if (!targets[i].IsCreated()) throw new InvalidOperationException("The graphics device lost a VR texture. Toggle VR off and on.");
                    Camera eye=eyes[i];
                    eye.CopyFrom(source);
                    eye.ResetWorldToCameraMatrix();
                    eye.enabled=false;
                    eye.targetTexture=targets[i];
                    eye.rect=new Rect(0,0,1,1);
                    eye.aspect=(float)targets[i].width/targets[i].height;
                    eye.projectionMatrix=projections[i];
                    eye.transform.position=basePosition+baseRotation*(offset+headRotation*ToUnity(VrMath.Position(eyeInfo[i].eyeToHead)));
                    eye.transform.rotation=baseRotation*headRotation*ToUnity(VrMath.Rotation(eyeInfo[i].eyeToHead));
                    eye.Render();
                }
            } finally {
                if (aimRenderer!=null) aimRenderer.enabled=false;
            }
            Native.Check(Native.MSCVR_QueueFrame(panel ? 1 : 0));
            GL.IssuePluginEvent(Native.RenderEvent);
        }

        private void UpdateProjection()
        {
            float near=Math.Max(0.02f,source.nearClipPlane);
            float far=Math.Max(near+1,source.farClipPlane);
            if (near==projectionNear && far==projectionFar) return;
            for (int i=0;i<2;i++) {
                float[] values=VrMath.Projection(eyeInfo[i],near,far);
                Matrix4x4 m=new Matrix4x4();
                for (int row=0;row<4;row++) for (int col=0;col<4;col++) m[row,col]=values[row*4+col];
                projections[i]=m;
            }
            projectionNear=near; projectionFar=far;
        }

        private void CapturePanel()
        {
            if (Time.realtimeSinceStartup<nextPanelCapture || Screen.width<16 || Screen.height<16) return;
            nextPanelCapture=Time.realtimeSinceStartup+1f/config.PanelFramesPerSecond;
            if (Screen.width>4096 || Screen.height>4096) {
                panel=false;
                Log("Desktop-panel capture requires a game window at most 4096 pixels on each side. Use 1280x720 or 1920x1080.",true);
                return;
            }
            if (panelTexture==null || panelTexture.width!=Screen.width || panelTexture.height!=Screen.height) {
                Native.Check(Native.MSCVR_SetHudTexture(IntPtr.Zero,0));
                if (panelTexture!=null) UnityEngine.Object.Destroy(panelTexture);
                panelTexture=new Texture2D(Screen.width,Screen.height,TextureFormat.RGBA32,false);
                panelTexture.name="MSC Look VR desktop panel";
                panelTexture.hideFlags=HideFlags.HideAndDontSave;
                panelTexture.wrapMode=TextureWrapMode.Clamp;
                panelTexture.filterMode=FilterMode.Bilinear;
            }
            RenderTexture previous=RenderTexture.active;
            try {
                RenderTexture.active=null;
                // End of frame includes Unity OnGUI and the game's normal HUD.
                // Readback is deliberately throttled and only runs with F9 on.
                panelTexture.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0,false);
                panelTexture.Apply(false,false);
                Native.Check(Native.MSCVR_SetHudTexture(panelTexture.GetNativeTexturePtr(),config.FlipPanel ? 1 : 0));
            } finally { RenderTexture.active=previous; }
        }

        private Camera FindSource()
        {
            if (source!=null && source.enabled && source.gameObject.activeInHierarchy &&
                Time.realtimeSinceStartup<nextCameraSearch) return source;
            nextCameraSearch=Time.realtimeSinceStartup+0.25f;
            Camera main=Camera.main;
            Camera best=null;
            int bestScore=int.MinValue;
            foreach (Camera camera in Camera.allCameras) {
                if (camera==eyes[0] || camera==eyes[1] || !camera.enabled || !camera.gameObject.activeInHierarchy ||
                    camera.orthographic || camera.targetTexture!=null || camera.cullingMask==0) continue;
                string name=camera.name;
                int score=0;
                if (string.Equals(name,config.CameraName,StringComparison.OrdinalIgnoreCase)) score+=10000;
                if (camera==main) score+=1000;
                if (name.IndexOf("fps",StringComparison.OrdinalIgnoreCase)>=0) score+=500;
                if (name.IndexOf("player",StringComparison.OrdinalIgnoreCase)>=0) score+=200;
                if (camera.rect.width<0.9f || camera.rect.height<0.9f) score-=2000;
                if (name.IndexOf("mirror",StringComparison.OrdinalIgnoreCase)>=0 ||
                    name.IndexOf("reflection",StringComparison.OrdinalIgnoreCase)>=0) score-=5000;
                if (score>bestScore) { best=camera; bestScore=score; }
            }
            return best;
        }

        private void CreateAimDot()
        {
            Shader shader=Shader.Find("Unlit/Color");
            if (shader==null) { Log("Unlit/Color shader unavailable; use the normal crosshair in the F9 panel.",false); return; }
            aimDot=GameObject.CreatePrimitive(PrimitiveType.Sphere);
            aimDot.name="MSC Look VR mouse aim";
            aimDot.hideFlags=HideFlags.HideAndDontSave;
            aimDot.transform.parent=transform;
            Collider collider=aimDot.GetComponent<Collider>();
            if (collider!=null) { collider.enabled=false; UnityEngine.Object.Destroy(collider); }
            aimMaterial=new Material(shader);
            aimMaterial.hideFlags=HideFlags.HideAndDontSave;
            aimMaterial.color=new Color(1f,0.85f,0.2f,1f);
            aimRenderer=aimDot.GetComponent<Renderer>();
            aimRenderer.sharedMaterial=aimMaterial;
            aimRenderer.enabled=false;
        }
        private void UpdateAimDot()
        {
            if (aimDot==null) return;
            int layer=0;
            while (layer<31 && (source.cullingMask & (1<<layer))==0) layer++;
            aimDot.layer=layer;
            float distance=1.2f;
            RaycastHit hit;
            if (Physics.Raycast(source.transform.position,source.transform.forward,out hit,1.2f,source.cullingMask))
                distance=Math.Max(0.08f,hit.distance-0.015f);
            aimDot.transform.position=source.transform.position+source.transform.forward*distance;
            aimDot.transform.localScale=Vector3.one*(0.004f*distance);
        }

        public void StopVR(bool announce)
        {
            bool wasActive=vrActive;
            vrActive=false;
            if (nativeStarted) {
                try { Native.MSCVR_Stop(); }
                catch (Exception ex) { Log("Native shutdown: "+ex.Message,true); }
                nativeStarted=false;
            }
            for (int i=0;i<2;i++) {
                if (eyes[i]!=null) { UnityEngine.Object.Destroy(eyes[i].gameObject); eyes[i]=null; }
                if (targets[i]!=null) { targets[i].Release(); UnityEngine.Object.Destroy(targets[i]); targets[i]=null; }
            }
            if (panelTexture!=null) { UnityEngine.Object.Destroy(panelTexture); panelTexture=null; }
            if (aimDot!=null) { UnityEngine.Object.Destroy(aimDot); aimDot=null; aimRenderer=null; }
            if (aimMaterial!=null) { UnityEngine.Object.Destroy(aimMaterial); aimMaterial=null; }
            if (performanceChanged) {
                QualitySettings.vSyncCount=oldVsync; Application.targetFrameRate=oldFrameRate; Application.runInBackground=oldBackground;
                performanceChanged=false;
            }
            source=null;
            if (announce && wasActive) Log("VR off. Normal game rendering and frame-rate settings restored.",false);
        }
        private void OnDestroy() { StopVR(false); }
        private void OnApplicationQuit() { StopVR(false); }
        private void OnGUI()
        {
            if (Time.realtimeSinceStartup<messageUntil)
                GUI.Box(new Rect(15,15,Math.Min(900,Screen.width-30),65),message);
        }
        private void Notify(string text) { message="MSC Look VR: "+text; messageUntil=Time.realtimeSinceStartup+7; }
        private void Log(string text, bool isError)
        {
            Notify(text);
            if (isError) ModConsole.Error("[MSC Look VR] "+text); else ModConsole.Print("[MSC Look VR] "+text);
            try {
                if (!string.IsNullOrEmpty(folder)) File.AppendAllText(Path.Combine(folder,"MSCLookVR.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" "+(isError ? "ERROR " : "INFO ")+text+Environment.NewLine);
            } catch { /* Logging must never stop gameplay. */ }
        }
        private static string CameraPath(Camera camera)
        {
            string path=camera.name;
            Transform t=camera.transform.parent;
            while (t!=null) { path=t.name+"/"+path; t=t.parent; }
            return path;
        }
        private static Vector3 ToUnity(V3 v) { return new Vector3(v.x,v.y,v.z); }
        private static Quaternion ToUnity(Q4 q) { return new Quaternion(q.x,q.y,q.z,q.w); }
    }
}
