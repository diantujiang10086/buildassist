using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

// 运行时诊断探针：随验证场景打包进 APK，用于定位“进程存活、帧持续提交但画面全黑”的问题。
// 记录图形设备信息、相机状态、帧缓冲回读平均颜色，并在运行数秒后保存一张 Unity 自身截图
// （ScreenCapture.CaptureScreenshot 写入 persistentDataPath，可经 adb 取出与系统截图对比）。
public class ValidationRuntimeProbe : MonoBehaviour
{
    int frames;
    float nextLog;
    bool shotRequested;
    int colorSamples;
    int preCount;
    int postCount;

    void OnPreRender()
    {
        preCount++;
        if (preCount <= 3) Debug.Log("RUNTIME_PROBE_PRERENDER n=" + preCount + " frame=" + Time.frameCount);
    }

    void OnPostRender()
    {
        postCount++;
        if (postCount <= 3) Debug.Log("RUNTIME_PROBE_POSTRENDER n=" + postCount + " frame=" + Time.frameCount);
    }

    void Start()
    {
        string rp = "unknown";
#if UNITY_2019_1_OR_NEWER
        try { rp = GraphicsSettings.currentRenderPipeline == null ? "null(builtin)" : GraphicsSettings.currentRenderPipeline.GetType().Name; }
        catch (Exception) { rp = "err"; }
#endif
        Debug.Log("RUNTIME_PROBE_START gfx=" + SystemInfo.graphicsDeviceType
            + " ver=" + SystemInfo.graphicsDeviceVersion
            + " shaderLevel=" + SystemInfo.graphicsShaderLevel
            + " screen=" + Screen.width + "x" + Screen.height
            + " dpi=" + Screen.dpi
            + " camMain=" + (Camera.main != null)
            + " renderPipeline=" + rp
            + " persistent=" + Application.persistentDataPath);
        LogState("START");
        StartCoroutine(EndOfFrameCheck());
    }

    void Update()
    {
        frames++;
        if (Time.realtimeSinceStartup > nextLog)
        {
            nextLog = Time.realtimeSinceStartup + 2f;
            LogState("TICK");
        }
        if (!shotRequested && Time.realtimeSinceStartup > 6f)
        {
            shotRequested = true;
            Debug.Log("RUNTIME_PROBE_SHOT_SKIPPED ScreenCapture unavailable; use ReadPixels samples");
        }
    }

    void LogState(string tag)
    {
        Camera cam = Camera.main;
        string camInfo = cam == null
            ? "null"
            : ("px=" + cam.pixelWidth + "x" + cam.pixelHeight
                + " bg=" + cam.backgroundColor
                + " clear=" + cam.clearFlags
                + " enabled=" + cam.enabled
                + " target=" + (cam.targetTexture == null ? "null" : cam.targetTexture.name));
        Debug.Log("RUNTIME_PROBE_" + tag
            + " frame=" + Time.frameCount
            + " t=" + Time.realtimeSinceStartup.ToString("F1")
            + " screen=" + Screen.width + "x" + Screen.height
            + " gfx=" + SystemInfo.graphicsDeviceType
            + " cam=" + camInfo);
    }

    IEnumerator EndOfFrameCheck()
    {
        while (true)
        {
            yield return new WaitForEndOfFrame();
            if (colorSamples < 4 && Time.realtimeSinceStartup > 3f)
            {
                colorSamples++;
                try
                {
                    int w = Mathf.Max(1, Screen.width / 16);
                    int h = Mathf.Max(1, Screen.height / 16);
                    Texture2D tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
                    tex.Apply();
                    Color32[] px = tex.GetPixels32();
                    long r = 0, g = 0, b = 0;
                    for (int i = 0; i < px.Length; i++) { r += px[i].r; g += px[i].g; b += px[i].b; }
                    int n = px.Length;
                    Color32 center = px[(h / 2) * w + (w / 2)];
                    Color32 corner = px[0];
                    Debug.Log("RUNTIME_PROBE_FB sample=" + colorSamples
                        + " avgRGB=(" + (r / n) + "," + (g / n) + "," + (b / n) + ")"
                        + " center=(" + center.r + "," + center.g + "," + center.b + ")"
                        + " corner=(" + corner.r + "," + corner.g + "," + corner.b + ")"
                        + " size=" + w + "x" + h);
                    Destroy(tex);

                    // 离屏渲染测试：把相机渲染到 RenderTexture 再回读，验证 GL 绘制/着色器是否正常
                    Camera cam = Camera.main;
                    if (cam != null)
                    {
                        RenderTexture rt = new RenderTexture(160, 90, 24, RenderTextureFormat.ARGB32);
                        rt.Create();
                        RenderTexture prev = cam.targetTexture;
                        cam.targetTexture = rt;
                        cam.Render();
                        RenderTexture prevActive = RenderTexture.active;
                        RenderTexture.active = rt;
                        Texture2D rtTex = new Texture2D(160, 90, TextureFormat.RGB24, false);
                        rtTex.ReadPixels(new Rect(0, 0, 160, 90), 0, 0);
                        rtTex.Apply();
                        Color32[] rp = rtTex.GetPixels32();
                        long rr = 0, rg = 0, rb = 0;
                        for (int i = 0; i < rp.Length; i++) { rr += rp[i].r; rg += rp[i].g; rb += rp[i].b; }
                        int rn = rp.Length;
                        Color32 rc = rp[(90 / 2) * 160 + (160 / 2)];
                        Color32 rcorner = rp[0];
                        Debug.Log("RUNTIME_PROBE_RT sample=" + colorSamples
                            + " avgRGB=(" + (rr / rn) + "," + (rg / rn) + "," + (rb / rn) + ")"
                            + " center=(" + rc.r + "," + rc.g + "," + rc.b + ")"
                            + " corner=(" + rcorner.r + "," + rcorner.g + "," + rcorner.b + ")");
                        RenderTexture.active = prevActive;
                        cam.targetTexture = prev;
                        Destroy(rtTex);
                        rt.Release();
                        Destroy(rt);
                    }
                }
                catch (Exception e)
                {
                    Debug.Log("RUNTIME_PROBE_FB_FAIL " + e);
                }
            }
        }
    }
}
