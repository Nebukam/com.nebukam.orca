using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA.Samples
{

    /// <summary>
    /// Thousands of agents on the ground, with nothing computed on the main thread: a job tells where they want to go,
    /// the simulation moves them, and another job gets them ready to be rendered.
    /// </summary>
    public class ORCACrowd : MonoBehaviour
    {

        public int agentCount = 10000;
        [Tooltip("Ground available for each agent, in square units.")]
        public float areaPerAgent = 4f;
        public float speed = 3f;
        public int pillarCount = 60;

        [Header("Rendering")]
        public Mesh agentMesh;
        public Mesh pillarMesh;
        public Color agentColor = new Color(1f, 0.6f, 0.2f);
        public Color pillarColor = Color.gray;

        [SerializeField, HideInInspector]
        Material m_material;

        ORCASimulation m_simulation;
        NativeArray<float3> m_goals;
        NativeArray<Unity.Mathematics.Random> m_randoms;
        NativeArray<Matrix4x4> m_matrices;
        NativeArray<Matrix4x4> m_pillars;
        Material m_agentMaterial;
        Material m_pillarMaterial;
        JobHandle m_rendering;

        float halfSide => 0.5f * sqrt(agentCount * areaPerAgent);

        void OnEnable()
        {

            var random = new Unity.Mathematics.Random(1234);
            m_simulation = new ORCASimulation(AxisPair.XZ, agentCount);
            m_goals = new NativeArray<float3>(agentCount, Allocator.Persistent);
            m_randoms = new NativeArray<Unity.Mathematics.Random>(agentCount, Allocator.Persistent);
            m_matrices = new NativeArray<Matrix4x4>(agentCount, Allocator.Persistent);
            m_pillars = new NativeArray<Matrix4x4>(pillarCount, Allocator.Persistent);
            m_agentMaterial = new Material(m_material) { color = agentColor };
            m_pillarMaterial = new Material(m_material) { color = pillarColor };

            for (int i = 0; i < pillarCount; i++)
            {
                float radius = random.NextFloat(1f, 4f);
                float2 center = random.NextFloat2(-halfSide, halfSide);
                var points = new float3[8];
                for (int j = 0; j < points.Length; j++)
                {
                    sincos(2f * PI * j / points.Length, out float z, out float x); // counter-clockwise, seen from above
                    points[j] = float3(center.x + x * radius, 0f, center.y + z * radius);
                }
                m_simulation.AddObstacle(points);
                m_pillars[i] = Matrix4x4.TRS(new Vector3(center.x, 2f, center.y), Quaternion.identity, new Vector3(2f * radius, 2f, 2f * radius));
            }

            AgentSettings settings = AgentSettings.Default;
            settings.maxSpeed = speed * 1.5f;
            settings.neighborDist = 8f;
            settings.maxNeighbors = 12;
            settings.timeHorizon = 2f;

            for (int i = 0; i < agentCount; i++)
            {
                settings.radius = settings.radiusObst = random.NextFloat(0.3f, 0.5f);
                m_simulation.AddAgent(float3(random.NextFloat(-halfSide, halfSide), 0f, random.NextFloat(-halfSide, halfSide)), settings);
                m_randoms[i] = Unity.Mathematics.Random.CreateFromIndex((uint)i);
                m_goals[i] = m_simulation.positions[i];
            }

        }

        void Update()
        {

            // Wait for what was started during the previous frame, and draw it.
            m_rendering.Complete();
            m_simulation.Complete();
            Render(agentMesh, m_agentMaterial, m_matrices);
            Render(pillarMesh, m_pillarMaterial, m_pillars);

            JobHandle steering = new SteerJob
            {
                halfSide = halfSide,
                speed = speed,
                goals = m_goals,
                randoms = m_randoms,
                positions = m_simulation.positions,
                prefVelocities = m_simulation.prefVelocities
            }.Schedule(agentCount, 256);

            JobHandle step = m_simulation.Schedule(Time.deltaTime, steering);

            m_rendering = new MatricesJob
            {
                positions = m_simulation.positions,
                velocities = m_simulation.velocities,
                settings = m_simulation.settings,
                matrices = m_matrices
            }.Schedule(agentCount, 256, step);

            JobHandle.ScheduleBatchedJobs();

        }

        static void Render(Mesh mesh, Material material, NativeArray<Matrix4x4> matrices)
        {
            const int maxPerCall = 1000;
            var parameters = new RenderParams(material) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
            for (int i = 0; i < matrices.Length; i += maxPerCall)
            {
                Graphics.RenderMeshInstanced(parameters, mesh, 0, matrices, min(maxPerCall, matrices.Length - i), i);
            }
        }

        void OnDisable()
        {
            m_rendering.Complete();
            m_simulation.Dispose();
            m_goals.Dispose();
            m_randoms.Dispose();
            m_matrices.Dispose();
            m_pillars.Dispose();
            Destroy(m_agentMaterial);
            Destroy(m_pillarMaterial);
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
            if (m_material == null || m_material.shader != shader) { m_material = new Material(shader) { enableInstancing = true }; }
        }
#endif

        /// <summary>
        /// Go to a random place, and to another one once there.
        /// </summary>
        [BurstCompile]
        struct SteerJob : IJobParallelFor
        {

            public float halfSide;
            public float speed;
            public NativeArray<float3> goals;
            public NativeArray<Unity.Mathematics.Random> randoms;
            [ReadOnly] public NativeArray<float3> positions;
            [WriteOnly] public NativeArray<float3> prefVelocities;

            public void Execute(int index)
            {
                float3 toGoal = goals[index] - positions[index];
                if (length(toGoal) < 5f) // close enough, it could be inside a pillar
                {
                    Unity.Mathematics.Random random = randoms[index];
                    goals[index] = float3(random.NextFloat(-halfSide, halfSide), 0f, random.NextFloat(-halfSide, halfSide));
                    randoms[index] = random;
                    toGoal = goals[index] - positions[index];
                }
                prefVelocities[index] = normalizesafe(toGoal) * speed;
            }

        }

        /// <summary>
        /// Capsules of two units on the ground, looking where they go.
        /// </summary>
        [BurstCompile]
        struct MatricesJob : IJobParallelFor
        {

            [ReadOnly] public NativeArray<float3> positions;
            [ReadOnly] public NativeArray<float3> velocities;
            [ReadOnly] public NativeArray<AgentSettings> settings;
            [WriteOnly] public NativeArray<Matrix4x4> matrices;

            public void Execute(int index)
            {
                float width = 2f * settings[index].radius;
                quaternion rotation = Unity.Mathematics.quaternion.LookRotationSafe(velocities[index], up());
                matrices[index] = Unity.Mathematics.float4x4.TRS(positions[index] + float3(0f, width, 0f), rotation, width);
            }

        }

    }

}
