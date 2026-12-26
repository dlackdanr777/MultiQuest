#if UNITY_ANDROID && !UNITY_EDITOR && MQ_XR03_QA && !XR_PERF_PROBE
using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace MQ.Diagnostics
{
    // Only compiled in an explicitly opted-in Android QA build.
    public sealed class MQXrProbe : MonoBehaviour
    {
        [Serializable] sealed class Packet
        {
            public int schema=3, width,height,scene,frames,slow,seq;
            public float hz,fps,mainMs,renderMs,cpuMs,gpuMs,gcBytes,batches,draws,scale;
            public float p50Ms,p95Ms,p99Ms,windowMs,gpuPct=-1;
            public long stamp;
            public string marker="";
        }
        public static int EventCode;
        static MQXrProbe owner;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if(owner!=null)return;
            var go=new GameObject("MQ XR QA");
            DontDestroyOnLoad(go);
            owner=go.AddComponent<MQXrProbe>();
        }
        readonly List<XRDisplaySubsystem> displays=new List<XRDisplaySubsystem>();
        readonly MQXrWindow window=new MQXrWindow();
        readonly Packet d=new Packet();
        readonly FrameTiming[] timings=new FrameTiming[1];
        AndroidJavaClass clock,log;
        ProfilerRecorder main,render,gc,batch,draw;
        double prev,refreshAt;
        bool paused,primed;
        int scene,eventId;
        float hz=-1;
        XRDisplaySubsystem display;
        static ProfilerRecorder Open(ProfilerCategory cat,string name)
        {
            try{return ProfilerRecorder.StartNew(cat,name,1);}
            catch(Exception){return default;}
        }
        static float Read(ProfilerRecorder r,float factor=1f)
        {
            return r.Valid && r.Count>0 && r.LastValue>=0?r.LastValue*factor:-1;
        }
        void OnEnable()
        {
            try
            {
                clock=new AndroidJavaClass("android.os.SystemClock");
                log=new AndroidJavaClass("android.util.Log");
                main=Open(ProfilerCategory.Internal,"Main Thread");
                render=Open(ProfilerCategory.Internal,"Render Thread");
                gc=Open(ProfilerCategory.Memory,"GC Allocated In Frame");
                batch=Open(ProfilerCategory.Render,"Batches Count");
                draw=Open(ProfilerCategory.Render,"Draw Calls Count");
                ResetSample();
            }
            catch(Exception){enabled=false;}
        }
        void OnDisable()
        {
            if(main.Valid)main.Dispose();
            if(render.Valid)render.Dispose();
            if(gc.Valid)gc.Dispose();
            if(batch.Valid)batch.Dispose();
            if(draw.Valid)draw.Dispose();
            clock?.Dispose();log?.Dispose();clock=log=null;
        }
        void ResetSample(){window.Clear();refreshAt=prev=0;primed=false;}
        void OnApplicationPause(bool value){paused=value;ResetSample();}
        void OnApplicationFocus(bool value){ResetSample();}
        void LateUpdate()
        {
            if(paused)return;
            try { Tick(); }
            catch(Exception){enabled=false;Debug.LogWarning("MQ XR QA disabled");}
        }
        void Tick()
        {
            double now=Time.realtimeSinceStartupAsDouble;
            int current=SceneManager.GetActiveScene().buildIndex;
            float oldHz=hz;
            if(now>=refreshAt)
            {
                refreshAt=now+1;
                displays.Clear();SubsystemManager.GetInstances(displays);
                display=null;hz=-1;
                foreach(var item in displays)
                {
                    if(!item.running)continue;
                    display=item;
                    if(item.TryGetDisplayRefreshRate(out var h) && h>0 && h<=1000)hz=h;
                    break;
                }
            }
            double elapsed=(now-prev)*1000;
            bool boundary=prev==0 || current!=scene || EventCode!=eventId || Math.Abs(oldHz-hz)>0.1f;
            scene=current;eventId=EventCode;prev=now;
            if(boundary || !window.Add(elapsed,hz)){window.Clear();primed=false;return;}
            if(window.Duration<2000)return;
            window.Sort();
            d.p50Ms=window.Rank(50);d.p95Ms=window.Rank(95);d.p99Ms=window.Rank(99);
            d.windowMs=(float)window.Duration;d.frames=window.Count;
            d.fps=(float)(1000*window.Count/window.Duration);
            d.hz=hz;d.slow=hz>0?window.Over:-1;
            d.mainMs=Read(main,1e-6f);d.renderMs=Read(render,1e-6f);
            d.gcBytes=Read(gc);d.batches=Read(batch);d.draws=Read(draw);
            d.cpuMs=d.gpuMs=-1;
            if(primed && FrameTimingManager.GetLatestTimings(1,timings)>0)
            {
                if(timings[0].cpuFrameTime>0)d.cpuMs=(float)timings[0].cpuFrameTime;
                if(timings[0].gpuFrameTime>0)d.gpuMs=(float)timings[0].gpuFrameTime;
            }
            FrameTimingManager.CaptureFrameTimings();primed=true;
            if(display!=null && display.running && display.TryGetAppGPUTimeLastFrame(out var sec) && sec>0)
                d.gpuMs=sec*1000;
            d.width=XRSettings.eyeTextureWidth;d.height=XRSettings.eyeTextureHeight;
            d.scale=XRSettings.renderViewportScale;d.scene=scene;d.marker=eventId.ToString();
            d.stamp=clock.CallStatic<long>("elapsedRealtime");d.seq++;
            log.CallStatic<int>("i","XRPerfProbe",JsonUtility.ToJson(d));
            window.Clear();
        }
    }
}
#endif
