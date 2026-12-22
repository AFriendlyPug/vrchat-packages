using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AFriendlyPug.SceneAA
{
    /// <summary>
    /// Keeps every Scene view at the MSAA level of the active Quality level.
    /// Unity creates the Scene view's render texture without MSAA but keeps the sample count once it is changed,
    /// so it only needs setting again when a view gets a new texture or the Quality setting changes.
    /// </summary>
    [InitializeOnLoad]
    internal static class SceneViewAntiAliasing
    {
        static SceneViewAntiAliasing() => EditorApplication.update += Apply;

        private static void Apply()
        {
            // URP and HDRP have their own anti-aliasing settings.
            if (GraphicsSettings.currentRenderPipeline != null) return;

            foreach (SceneView view in SceneView.sceneViews)
            {
                Camera camera = view.camera;
                RenderTexture target = camera != null ? camera.targetTexture : null;
                if (target == null) continue;

                // MSAA does not work with deferred rendering.
                bool deferred = camera.actualRenderingPath == RenderingPath.DeferredShading;
                int samples = deferred ? 1 : Mathf.Max(1, QualitySettings.antiAliasing);
                if (target.antiAliasing == samples) continue;

                target.Release(); // The sample count can only change while the texture is released.
                target.antiAliasing = samples;
                view.Repaint();
            }
        }
    }
}
