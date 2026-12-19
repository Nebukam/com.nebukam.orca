using UnityEngine;
using UnityEngine.Rendering;

namespace Nebukam.ORCA.Samples
{

    /// <summary>
    /// Gives a color to everything under this object. It has nothing to do with the simulation,
    /// it is there for the scene to look right with any render pipeline, playing or not.
    /// </summary>
    [ExecuteAlways]
    public class SampleColor : MonoBehaviour
    {

        public Color color = Color.white;

        [SerializeField, HideInInspector]
        Material m_material;

        void OnEnable()
        {
            foreach (Renderer renderer in GetComponentsInChildren<Renderer>()) { renderer.sharedMaterial = m_material; }
        }

#if UNITY_EDITOR
        /// <summary>
        /// Use the default shader of whatever render pipeline the project has. It is done in the editor for the material to be part
        /// of the scene, and as a result of builds: they only contain the shaders that are used.
        /// </summary>
        void OnValidate()
        {
            RenderPipelineAsset pipeline = GraphicsSettings.currentRenderPipeline;
            Shader shader = pipeline != null ? pipeline.defaultShader : Shader.Find("Standard");
            if (m_material == null || m_material.shader != shader) { m_material = new Material(shader); }
            m_material.color = color;
        }
#endif

    }

}
