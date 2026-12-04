// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections;
using System.IO;
using System.Diagnostics;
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
        private readonly EyeRenderGuard[] eyeGuards=new EyeRenderGuard[2];
        private readonly RenderTexture[] targets=new RenderTexture[2];
        private readonly EyeInfo[] eyeInfo=new EyeInfo[2];
        private readonly Matrix4x4[] projections=new Matrix4x4[2];
        private readonly float[] opticalAspect=new float[2],opticalFov=new float[2];
        private float nextLensRefresh,nextMatrixReport,performanceSince;
        private double poseQueueMilliseconds,maximumPoseQueueMilliseconds;
        private int performanceFrames;
        private bool waitingForTracking;
        private StereoTextureLifecycle textureLifecycle;
        private int eyeWidth, eyeHeight, textureRecoveries, failedTextureFrames;
        private float nextTextureRetry, nextSubmissionReport;
        private int previousSubmitLeft=-1, previousSubmitRight=-1;
        private uint previousFocusPid;
        private bool gameHasFocus=true;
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
            Log("MSC Look VR 0.1.3 ready. Load your save, connect Quest 3 through Steam Link, then press "+config.ToggleKey+". Unity "+Application.unityVersion+"; "+SystemInfo.graphicsDeviceVersion+"; "+SystemInfo.graphicsDeviceName,false);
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
                if (Native.MSCVR_GetAbiVersion()!=4)
                    throw new InvalidOperationException("Native and managed mod versions do not match. Reinstall both mod DLLs.");
                Native.Check(Native.MSCVR_Start());
                nativeStarted=true;
                int width,height;
                Native.Check(Native.MSCVR_GetRecommendedSize(out width,out height));
                if (width<16 || height<16) throw new InvalidOperationException("SteamVR reported an invalid eye resolution.");
                float scale=config.ResolutionScale;
                scale=Math.Min(scale,(float)config.MaxEyeDimension/Math.Max(width,height));
                width=Math.Max(64,(int)(width*scale)); height=Math.Max(64,(int)(height*scale));
                eyeWidth=width; eyeHeight=height;
                for (int i=0;i<2;i++) {
                    Native.Check(Native.MSCVR_GetEyeInfo(i,out eyeInfo[i]));
                    targets[i]=NewEyeTarget(i);
                    EnsureEyeCamera(i);
                }
                textureLifecycle=new StereoTextureLifecycle(new EyeFrameTarget(this,0),new EyeFrameTarget(this,1),BindRenderedEyes);
                textureRecoveries=failedTextureFrames=0;
                nextTextureRetry=nextSubmissionReport=0;
                previousSubmitLeft=previousSubmitRight=-1;
                previousFocusPid=0;
                nextLensRefresh=nextMatrixReport=0;
                performanceSince=Time.realtimeSinceStartup;
                performanceFrames=0;poseQueueMilliseconds=maximumPoseQueueMilliseconds=0;
                waitingForTracking=false;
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
                Log("VR 0.1.3 initialized: "+width+" x "+height+" per eye; camera "+CameraPath(source)+". Awaiting the first stereo submit. "+config.PanelKey+" panel; "+config.RecenterKey+" recenter.",false);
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
            if (Time.realtimeSinceStartup<nextTextureRetry) return;
            bool discontinuity=firstFrame;
            Camera current=FindSource();
            if (current==null) throw new InvalidOperationException("The game camera is unavailable. VR can be enabled again after the save finishes loading.");
            if (current!=source) {
                source=current; projectionNear=-1;
                discontinuity=true;
                Log("Camera changed to "+CameraPath(source),false);
            }
            PoseInfo pose;
            Native.Check(Native.MSCVR_BeginFrame(out pose));
            long poseTimestamp=Stopwatch.GetTimestamp();
            if (firstFrame && Native.MSCVR_GetRenderCallbacks()>0) {
                firstFrame=false;
                Log("Render-thread VR callback active. Reporting the actual SteamVR submission/focus status separately.",false);
                Log(Native.GraphicsInfo(),false);
                int overlayError=Native.MSCVR_GetOverlayError();
                if (overlayError!=0) Log("SteamVR desktop panel error "+overlayError+"; the stereo world view can continue.",true);
            }
            ReportSubmissionStatus();
            if (pose.valid==0) {
                if (!waitingForTracking) Log("Waiting for a valid headset pose; no untracked eye image will be queued.",false);
                waitingForTracking=true;
                return;
            }
            if (waitingForTracking) {
                Log("Valid headset tracking resumed.",false);
                waitingForTracking=false;
                discontinuity=true;
            }
            if (pose.valid!=0) {
                Q4 rawRotation=VrMath.Rotation(pose.head);
                V3 rawPosition=VrMath.Position(pose.head);
                if (!calibrated || pendingRecenter) {
                    inverseReferenceYaw=VrMath.YawOnly(rawRotation).Inverse;
                    referencePosition=rawPosition;
                    calibrated=true; pendingRecenter=false;
                    discontinuity=true;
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
            if (UpdateProjection()) discontinuity=true;
            for (int i=0;i<2;i++) ConfigureEyeCamera(i);
            int recreatedMask;
            try {
                if (!textureLifecycle.PrepareFrame(out recreatedMask)) {
                    RetryTextureFrame("Could not allocate both eye targets",false);
                    return;
                }
            } catch (UnityException ex) {
                RetryTextureFrame("Unity could not restore the eye targets: "+ex.Message,true);
                return;
            }
            if (recreatedMask!=0) {
                textureRecoveries++;
                if (textureRecoveries<=3 || textureRecoveries%30==0)
                    Log("Eye targets created/restored ("+((recreatedMask&1)!=0 ? "left " : "")+
                        ((recreatedMask&2)!=0 ? "right" : "")+"). Native references will be refreshed after both eye renders. "+TextureState(),false);
            }
            Quaternion headRotation=ToUnity(lastHeadRotation);
            Vector3 offset=config.TrackPosition ? Vector3.ClampMagnitude(ToUnity(lastHeadPosition),config.MaxLeanMeters) : Vector3.zero;
            Vector3 basePosition=source.transform.position;
            Quaternion baseRotation=source.transform.rotation;
            UpdateAimDot();
            RenderTexture previousTarget=RenderTexture.active;
            if (previousTarget==targets[0] || previousTarget==targets[1] ||
                (previousTarget!=null && !previousTarget.IsCreated())) previousTarget=null;
            string renderFailure=null;
            if (aimRenderer!=null) aimRenderer.enabled=true;
            try {
                for (int i=0;i<2;i++) {
                    Camera eye=eyes[i];
                    if (eye.targetTexture!=targets[i]) eye.targetTexture=targets[i];
                    eye.transform.position=basePosition+baseRotation*(offset+headRotation*ToUnity(VrMath.Position(eyeInfo[i].eyeToHead)));
                    eye.transform.rotation=baseRotation*headRotation*ToUnity(VrMath.Rotation(eyeInfo[i].eyeToHead));
                    Vector3 eyePosition=eye.transform.position;
                    Quaternion eyeRotation=eye.transform.rotation;
                    Matrix4x4 view=ToMatrix(VrMath.ViewFromPose(new V3(eyePosition.x,eyePosition.y,eyePosition.z),
                        new Q4(eyeRotation.x,eyeRotation.y,eyeRotation.z,eyeRotation.w)));
                    eyeGuards[i].Prepare(eye,projections[i],view);
                    eye.Render();
                    textureLifecycle.EyeRendered(i);
                }
            } catch (UnityException ex) {
                renderFailure=ex.Message;
            } finally {
                if (aimRenderer!=null) aimRenderer.enabled=false;
                RenderTexture.active=previousTarget;
            }
            ReportEyeMatrices();
            if (renderFailure!=null) {
                RetryTextureFrame("Unity eye rendering failed: "+renderFailure,true);
                return;
            }
            try {
                if (!textureLifecycle.PublishRenderedFrame()) {
                    RetryTextureFrame("An eye target or native reference became invalid while rendering",false);
                    return;
                }
            } catch (UnityException ex) {
                RetryTextureFrame("Unity could not refresh the rendered texture references: "+ex.Message,true);
                return;
            }
            Native.Check(Native.MSCVR_QueueFrame(panel ? 1 : 0,ref pose.head,discontinuity ? 1 : 0));
            GL.IssuePluginEvent(Native.RenderEvent);
            RecordFrameTiming(poseTimestamp);
            failedTextureFrames=0;
            nextTextureRetry=0;
        }

        private sealed class EyeFrameTarget : IEyeFrameTarget
        {
            private readonly VrDriver owner;
            private readonly int index;
            public EyeFrameTarget(VrDriver driver, int eye) { owner=driver; index=eye; }
            public bool IsCreated { get { return owner.targets[index]!=null && owner.targets[index].IsCreated(); } }
            public bool Recreate() { return owner.RecreateEyeTarget(index); }
            public IntPtr NativePointer() { return IsCreated ? owner.targets[index].GetNativeTexturePtr() : IntPtr.Zero; }
        }

        private RenderTexture NewEyeTarget(int index)
        {
            RenderTexture target=new RenderTexture(eyeWidth,eyeHeight,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            target.name="MSC Look VR "+(index==0 ? "left" : "right");
            target.hideFlags=HideFlags.HideAndDontSave;
            target.antiAliasing=1;
            target.useMipMap=false;
            target.filterMode=FilterMode.Bilinear;
            target.wrapMode=TextureWrapMode.Clamp;
            return target;
        }

        private bool RecreateEyeTarget(int index)
        {
            if (eyes[index]!=null) eyes[index].targetTexture=null;
            if (targets[index]==null) targets[index]=NewEyeTarget(index);
            RenderTexture target=targets[index];
            RenderTexture previous=RenderTexture.active;
            if (previous==target || (previous!=null && !previous.IsCreated())) previous=null;
            try {
                if (RenderTexture.active==target) RenderTexture.active=null;
                target.Release();
                if (!target.Create()) return false;
                RenderTexture.active=target;
                GL.Clear(true,true,Color.black);
                return target.IsCreated();
            } finally { RenderTexture.active=previous; }
        }

        private void EnsureEyeCamera(int index)
        {
            if (eyes[index]!=null) return;
            GameObject eye=new GameObject("MSC Look VR "+(index==0 ? "left" : "right")+" camera");
            eye.hideFlags=HideFlags.HideAndDontSave;
            eye.transform.parent=transform;
            eyes[index]=eye.AddComponent<Camera>();
            eyeGuards[index]=eye.AddComponent<EyeRenderGuard>();
            eyes[index].enabled=false;
            eyes[index].hdr=false;
            eyes[index].rect=new Rect(0,0,1,1);
            eyes[index].aspect=(float)eyeWidth/eyeHeight;
        }

        private void ConfigureEyeCamera(int index)
        {
            EnsureEyeCamera(index);
            Camera eye=eyes[index];
            // Copy only view settings. CopyFrom also copies output-camera state,
            // so avoid resetting an attached eye target on every old-Unity frame.
            if (eye.enabled) eye.enabled=false;
            eye.clearFlags=source.clearFlags;
            eye.backgroundColor=source.backgroundColor;
            eye.cullingMask=source.cullingMask;
            if (eye.nearClipPlane!=projectionNear) eye.nearClipPlane=projectionNear;
            if (eye.farClipPlane!=projectionFar) eye.farClipPlane=projectionFar;
            eye.useOcclusionCulling=source.useOcclusionCulling;
            if (eye.renderingPath!=source.renderingPath) eye.renderingPath=source.renderingPath;
            if (eye.depthTextureMode!=source.depthTextureMode) eye.depthTextureMode=source.depthTextureMode;
            // The share bridge deliberately uses an 8-bit, non-MSAA output.
            if (eye.hdr) eye.hdr=false;
            if (opticalAspect[index]>0 && eye.aspect!=opticalAspect[index]) eye.aspect=opticalAspect[index];
            if (opticalFov[index]>0 && eye.fieldOfView!=opticalFov[index]) eye.fieldOfView=opticalFov[index];
        }

        private void BindRenderedEyes(IntPtr left, IntPtr right)
        {
            Native.Check(Native.MSCVR_SetEyeTextures(left,right,
                QualitySettings.activeColorSpace==ColorSpace.Linear ? 1 : 0,config.FlipEyes ? 1 : 0));
        }

        private void RetryTextureFrame(string reason, bool recreateBoth)
        {
            if (recreateBoth) textureLifecycle.RequestRecreation();
            failedTextureFrames++;
            string details=reason+". Attempt "+failedTextureFrames+"/8. "+TextureState();
            if (failedTextureFrames>=8)
                throw new InvalidOperationException("Eye textures could not be restored after 8 attempts. "+details);
            nextTextureRetry=Time.realtimeSinceStartup+0.25f;
            Log("Skipping this stereo frame and retrying eye-texture recovery: "+details,false);
        }

        private string TextureState()
        {
            return "Eyes="+eyeWidth+"x"+eyeHeight+"; created L="+
                (targets[0]!=null && targets[0].IsCreated())+", R="+(targets[1]!=null && targets[1].IsCreated())+
                "; screen="+Screen.width+"x"+Screen.height+"; fullscreen="+Screen.fullScreen+"; focused="+gameHasFocus+"; frame="+Time.frameCount;
        }

        private void ReportSubmissionStatus()
        {
            if (Native.MSCVR_GetRenderCallbacks()==0 || Time.realtimeSinceStartup<nextSubmissionReport) return;
            nextSubmissionReport=Time.realtimeSinceStartup+1;
            int left,right; uint focusPid,gamePid;
            if (Native.MSCVR_GetSubmissionStatus(out left,out right,out focusPid,out gamePid)!=0) return;
            if (left==previousSubmitLeft && right==previousSubmitRight && focusPid==previousFocusPid) return;
            previousSubmitLeft=left; previousSubmitRight=right; previousFocusPid=focusPid;
            string identity=" SteamVR scene PID="+focusPid+", game PID="+gamePid+".";
            if (left==0 && right==0)
                Log("SteamVR accepted both eye textures (left=0, right=0)."+identity,false);
            else if (left==101 || right==101)
                Log("SteamVR reports DoNotHaveFocus (left="+left+", right="+right+"). Hide the flat-screen theater/dashboard and activate MSC in SteamVR."+identity,false);
            else Log("SteamVR last eye results: left="+left+", right="+right+"."+identity,false);
        }

        private bool UpdateProjection()
        {
            float near=Math.Max(0.02f,source.nearClipPlane);
            float far=Math.Max(near+1,source.farClipPlane);
            if (near==projectionNear && far==projectionFar && Time.realtimeSinceStartup<nextLensRefresh) return false;
            bool changed=near!=projectionNear || far!=projectionFar;
            nextLensRefresh=Time.realtimeSinceStartup+2;
            for (int i=0;i<2;i++) {
                Native.Check(Native.MSCVR_GetEyeInfo(i,out eyeInfo[i]));
                Matrix44 runtime;
                Native.Check(Native.MSCVR_GetEyeProjection(i,near,far,out runtime));
                Matrix4x4 projection=ToMatrix(VrMath.ProjectionFromRuntime(runtime,near,far));
                bool lensChanged=MatrixDifference(projections[i],projection)>0.0001f;
                if (lensChanged || changed) {
                    Log("SteamVR "+(i==0 ? "left" : "right")+" projection: fx="+runtime.m00+", fy="+runtime.m11+
                        ", cx="+runtime.m02+", cy="+runtime.m12+"; raw L/R/T/B="+eyeInfo[i].left+"/"+eyeInfo[i].right+"/"+eyeInfo[i].top+"/"+eyeInfo[i].bottom+".",false);
                }
                changed=changed || lensChanged;
                projections[i]=projection;
                opticalAspect[i]=runtime.m11/runtime.m00;
                opticalFov[i]=(float)(2*Math.Atan(1/runtime.m11)*180/Math.PI);
            }
            projectionNear=near; projectionFar=far;
            return changed;
        }

        private void ReportEyeMatrices()
        {
            if (Time.realtimeSinceStartup<nextMatrixReport) return;
            nextMatrixReport=Time.realtimeSinceStartup+10;
            for (int i=0;i<2;i++) {
                EyeRenderGuard guard=eyeGuards[i];
                Log("Eye "+i+" pre-render callback="+guard.SawPreRender+
                    "; projection difference="+MatrixDifference(guard.ObservedProjection,projections[i])+
                    "; view difference="+MatrixDifference(guard.ObservedView,guard.RequestedView)+
                    "; native vertical flip="+config.FlipEyes+"; explicit view and render-pose submission enabled.",false);
            }
        }

        private void RecordFrameTiming(long poseTimestamp)
        {
            double milliseconds=(Stopwatch.GetTimestamp()-poseTimestamp)*1000.0/Stopwatch.Frequency;
            poseQueueMilliseconds+=milliseconds;
            maximumPoseQueueMilliseconds=Math.Max(maximumPoseQueueMilliseconds,milliseconds);
            performanceFrames++;
            float elapsed=Time.realtimeSinceStartup-performanceSince;
            if (elapsed<5) return;
            Log("Stereo queue cadence="+(performanceFrames/elapsed).ToString("F1")+" fps; CPU pose-to-queue average="+
                (poseQueueMilliseconds/performanceFrames).ToString("F1")+" ms, maximum="+maximumPoseQueueMilliseconds.ToString("F1")+
                " ms. These timings exclude the later native GPU copy and headset streaming.",false);
            performanceSince=Time.realtimeSinceStartup;
            performanceFrames=0;poseQueueMilliseconds=maximumPoseQueueMilliseconds=0;
        }

        private static Matrix4x4 ToMatrix(float[] rows)
        {
            Matrix4x4 m=new Matrix4x4();
            for(int row=0;row<4;row++)for(int col=0;col<4;col++)m[row,col]=rows[row*4+col];
            return m;
        }
        private static float MatrixDifference(Matrix4x4 a,Matrix4x4 b)
        {
            float result=0;
            for(int row=0;row<4;row++)for(int col=0;col<4;col++)result=Math.Max(result,Math.Abs(a[row,col]-b[row,col]));
            return result;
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
                eyeGuards[i]=null;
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
            textureLifecycle=null;
            if (announce && wasActive) Log("VR off. Normal game rendering and frame-rate settings restored.",false);
        }
        private void OnDestroy() { StopVR(false); }
        private void OnApplicationQuit() { StopVR(false); }
        private void OnApplicationFocus(bool focused) { gameHasFocus=focused; }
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
