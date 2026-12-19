using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nebukam.ORCA.Samples
{

    /// <summary>
    /// The two ways of having something move among agents.
    /// <para>
    /// The gate is an obstacle: agents can't go through, but only see where it is, not where it is going.
    /// </para>
    /// <para>
    /// The boulders are agents that aren't moved by the simulation. Others see them coming, and get out of the way.
    /// </para>
    /// </summary>
    public class ORCAMovingObstacles : MonoBehaviour
    {

        public int agentCount = 400;
        public float speed = 3f;

        [Header("Gate")]
        public float gateWidth = 14f;
        [Tooltip("How long it stays open then closed, in seconds.")]
        public float gatePeriod = 8f;

        [Header("Boulders")]
        public int boulderCount = 3;
        public float boulderRadius = 2.5f;
        public float boulderSpeed = 6f;

        [Header("Rendering")]
        public Mesh agentMesh;
        public Mesh boulderMesh;
        public Mesh boxMesh;

        [SerializeField, HideInInspector]
        Material m_material;

        const float k_HalfWidth = 40f, k_HalfDepth = 22f, k_WallThickness = 1f;

        ORCASimulation m_simulation;
        Unity.Mathematics.Random m_random;

        // Boulders come after the agents.
        AgentId[] m_agents;
        Transform[] m_characters;

        ObstacleId m_gate;
        Transform m_gateTransform;

        void OnEnable()
        {

            m_random = new Unity.Mathematics.Random(3);
            m_simulation = new ORCASimulation(AxisPair.XZ);

            Material wallMaterial = CreateMaterial(new Color(0.55f, 0.6f, 0.65f));
            Create("Ground", boxMesh, CreateMaterial(new Color(0.3f, 0.32f, 0.35f)),
                new Vector3(0f, -0.5f, 0f), new Vector3(2f * k_HalfWidth + 4f, 1f, 2f * k_HalfDepth + 4f));

            // The limits of the area. Points go clockwise, which keeps agents inside instead of outside.
            m_simulation.AddObstacle(new[]
            {
                math.float3(-k_HalfWidth, 0f, -k_HalfDepth), math.float3(-k_HalfWidth, 0f, k_HalfDepth),
                math.float3(k_HalfWidth, 0f, k_HalfDepth), math.float3(k_HalfWidth, 0f, -k_HalfDepth)
            });

            // A wall in the middle, with a gate.
            float wallDepth = k_HalfDepth - 0.5f * gateWidth;
            foreach (float side in new[] { -1f, 1f })
            {
                var center = new Vector3(0f, 1f, side * (k_HalfDepth - 0.5f * wallDepth));
                var size = new Vector3(k_WallThickness, 2f, wallDepth);
                m_simulation.AddObstacle(GetCorners(center, size));
                Create("Wall", boxMesh, wallMaterial, center, size);
            }

            m_gateTransform = Create("Gate", boxMesh, CreateMaterial(new Color(0.9f, 0.2f, 0.25f)),
                new Vector3(0f, 0.9f, 0f), new Vector3(0.8f * k_WallThickness, 1.8f, gateWidth));
            m_gate = m_simulation.AddObstacle(GetCorners(m_gateTransform.position, m_gateTransform.localScale), isDynamic: true);

            CreateAgents();

        }

        void CreateAgents()
        {

            m_agents = new AgentId[agentCount + boulderCount];
            m_characters = new Transform[m_agents.Length];
            Material toTheRight = CreateMaterial(new Color(1f, 0.6f, 0.2f)), toTheLeft = CreateMaterial(new Color(0.25f, 0.6f, 1f));

            AgentSettings settings = AgentSettings.Default;
            settings.maxSpeed = speed * 1.5f;
            settings.neighborDist = 8f;
            settings.timeHorizon = 2f;

            for (int i = 0; i < agentCount; i++)
            {
                // Each half of them is on one side, and wants to go to the other one.
                settings.radius = settings.radiusObst = m_random.NextFloat(0.3f, 0.5f);
                float direction = GetDirection(i);
                float3 position = math.float3(-direction * m_random.NextFloat(3f, k_HalfWidth - 1f), 0f, GetRandomLane(direction));
                m_agents[i] = m_simulation.AddAgent(position, settings);
                m_characters[i] = Create("Agent", agentMesh, direction > 0f ? toTheRight : toTheLeft, position, Vector3.one * 2f * settings.radius);
            }

            // It is up to this script to move them.
            settings.radius = boulderRadius;
            settings.navigationEnabled = false;
            Material boulderMaterial = CreateMaterial(new Color(0.75f, 0.75f, 0.7f));

            for (int i = agentCount; i < m_agents.Length; i++)
            {
                float3 position = math.float3((i % 2 == 0 ? -0.6f : 0.6f) * k_HalfWidth, 0f, (i - agentCount - 1) * 3f * boulderRadius);
                m_agents[i] = m_simulation.AddAgent(position, settings);
                m_simulation.SetVelocity(m_agents[i], math.float3(m_random.NextFloat2Direction() * boulderSpeed, 0f).xzy);
                m_characters[i] = Create("Boulder", boulderMesh, boulderMaterial, position, Vector3.one * 2f * boulderRadius);
            }

        }

        void Update()
        {

            // Wait for the step started during the previous frame. It is most likely over since a long time.
            m_simulation.Complete();

            MoveAgents();
            MoveBoulders();
            MoveGate();

            m_simulation.Schedule(Time.deltaTime);

        }

        /// <summary>
        /// Half of them go to the right, the other half to the left.
        /// </summary>
        static float GetDirection(int agent) { return agent % 2 == 0 ? 1f : -1f; }

        float GetRandomLane(float direction) { return -direction * m_random.NextFloat(1f, k_HalfDepth - 1f); }

        void MoveAgents()
        {

            // Agents are never removed, so their indices are the order they were added in.
            NativeArray<float3> positions = m_simulation.positions;
            NativeArray<float3> prefVelocities = m_simulation.prefVelocities;

            for (int i = 0; i < agentCount; i++)
            {

                float3 position = positions[i];
                m_characters[i].position = position + math.up() * m_characters[i].localScale.y;

                // Once at the other end, start again from the beginning.
                float direction = GetDirection(i);
                if (position.x * direction > k_HalfWidth - 3f)
                {
                    position = math.float3(direction * (2f - k_HalfWidth), 0f, GetRandomLane(direction));
                    positions[i] = position;
                }

                // Go through the gate, then straight ahead. Like in the street, each direction keeps to its right:
                // avoiding each other isn't enough to get two crowds through the same door.
                float2 lane = math.float2(0.75f, 0.5f * gateWidth - 0.75f);
                float3 goal = position.x * direction < 1f
                    ? math.float3(1.5f * direction, 0f, -direction * math.clamp(-direction * position.z, lane.x, lane.y))
                    : math.float3(k_HalfWidth * direction, 0f, position.z);
                prefVelocities[i] = math.normalizesafe(goal - position) * speed;

            }

        }

        /// <summary>
        /// Bounce around in each half of the area, away from the gate.
        /// </summary>
        void MoveBoulders()
        {
            for (int i = agentCount; i < m_agents.Length; i++)
            {

                float3 velocity = m_simulation.GetVelocity(m_agents[i]);
                float3 position = m_simulation.GetPosition(m_agents[i]) + velocity * Time.deltaTime;

                float side = math.sign(position.x);
                float2 min = math.float2(12f, boulderRadius - k_HalfDepth);
                float2 max = math.float2(k_HalfWidth, k_HalfDepth) - boulderRadius;
                if (position.x * side < min.x) { velocity.x = side * math.abs(velocity.x); }
                if (position.x * side > max.x) { velocity.x = -side * math.abs(velocity.x); }
                if (position.z < min.y) { velocity.z = math.abs(velocity.z); }
                if (position.z > max.y) { velocity.z = -math.abs(velocity.z); }

                m_simulation.SetPosition(m_agents[i], position);
                m_simulation.SetVelocity(m_agents[i], velocity); // this is how others know where it is going

                m_characters[i].position = position + math.up() * boulderRadius;
                m_characters[i].Rotate(Vector3.Cross(Vector3.up, velocity), math.degrees(math.length(velocity) * Time.deltaTime / boulderRadius), Space.World);

            }
        }

        /// <summary>
        /// Slide in the wall and back.
        /// </summary>
        void MoveGate()
        {
            float cycle = math.sin(math.PI * Time.time / gatePeriod);
            float opening = math.smoothstep(-0.15f, 0.15f, cycle);
            m_gateTransform.position = new Vector3(0f, 0.9f, opening * (gateWidth - 0.5f));
            m_simulation.SetObstaclePoints(m_gate, GetCorners(m_gateTransform.position, m_gateTransform.localScale));
        }

        void OnDisable()
        {
            m_simulation.Dispose();
            foreach (Transform child in transform) { Destroy(child.gameObject); }
        }

        #region Scene

        /// <summary>
        /// Counter-clockwise when seen from above, which makes it solid.
        /// </summary>
        static float3[] GetCorners(Vector3 center, Vector3 size)
        {
            float3 c = center, x = math.right() * size.x * 0.5f, z = math.forward() * size.z * 0.5f;
            return new[] { c - x - z, c + x - z, c + x + z, c - x + z };
        }

        Transform Create(string name, Mesh mesh, Material material, Vector3 position, Vector3 scale)
        {
            var created = new GameObject(name).transform;
            created.SetParent(transform);
            created.position = position;
            created.localScale = scale;
            created.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            created.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
            return created;
        }

        Material CreateMaterial(Color color) { return new Material(m_material) { color = color }; }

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
        }
#endif

        #endregion

    }

}
