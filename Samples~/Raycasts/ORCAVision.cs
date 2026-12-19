using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Nebukam.ORCA.Samples
{

    /// <summary>
    /// Someone looking around, with hundreds of rays at each frame. They stop on walls as well as on other agents,
    /// and the ones that are seen turn red.
    /// </summary>
    public class ORCAVision : MonoBehaviour
    {

        public int agentCount = 120;
        public int wallCount = 14;
        public float speed = 2f;

        [Header("Vision")]
        public int rayCount = 720;
        public float rayDistance = 14f;

        static readonly float2 k_HalfSize = math.float2(24f, 13.5f);

        ORCASimulation m_simulation;
        Unity.Mathematics.Random m_random;

        // The first one is the one looking.
        AgentId[] m_agents;
        float2[] m_goals;
        SpriteRenderer[] m_sprites;

        NativeArray<ORCARaycast> m_rays;
        NativeArray<ORCARaycastHit> m_hits;
        Vector3[] m_visionVertices;
        Mesh m_vision;

        void OnEnable()
        {

            m_random = new Unity.Mathematics.Random(8);
            m_simulation = new ORCASimulation();

            CreateWalls();
            CreateAgents();

            m_rays = new NativeArray<ORCARaycast>(rayCount, Allocator.Persistent);
            m_hits = new NativeArray<ORCARaycastHit>(rayCount, Allocator.Persistent);
            CreateVision();

        }

        void Update()
        {

            // Wait for the step started during the previous frame. It is most likely over since a long time.
            m_simulation.Complete();

            for (int i = 0; i < agentCount; i++)
            {

                float2 position = m_simulation.GetPosition(m_agents[i]).xy;
                m_sprites[i].transform.position = (Vector2)position;
                m_sprites[i].color = i == 0 ? new Color(1f, 0.85f, 0.3f) : new Color(0.45f, 0.7f, 1f);

                // Wander around, and change their mind every few seconds: they could be stuck behind a wall.
                float2 toGoal = m_goals[i] - position;
                if (math.length(toGoal) < 2f || m_random.NextFloat() < Time.deltaTime / 5f)
                {
                    m_goals[i] = m_random.NextFloat2(-k_HalfSize, k_HalfSize) * 0.95f;
                }
                m_simulation.SetPrefVelocity(m_agents[i], math.float3(math.normalizesafe(toGoal) * speed, 0f));

            }

            Look();

            // Start the next step, in the background.
            m_simulation.Schedule(Time.deltaTime);

        }

        void Look()
        {

            float3 eye = m_simulation.GetPosition(m_agents[0]);
            for (int i = 0; i < rayCount; i++)
            {
                math.sincos(2f * math.PI * i / rayCount, out float y, out float x);
                m_rays[i] = new ORCARaycast(eye, math.float3(x, y, 0f), rayDistance);
            }

            // It only takes a moment, so wait for it: what is seen has to match what is displayed at this very frame.
            // When that doesn't matter, let it run in the background along with the next step.
            m_simulation.ScheduleRaycasts(m_rays, m_hits);
            m_simulation.Complete();

            m_visionVertices[0] = eye;
            for (int i = 0; i < rayCount; i++)
            {

                // The closest agent and the closest obstacle are both reported: an agent can be behind a wall.
                ORCARaycastHit hit = m_hits[i];
                float3 end = eye + m_rays[i].direction * rayDistance;
                if (hit.hitObstacle) { end = hit.obstaclePoint; }
                if (hit.hitAgent && math.distance(eye, hit.agentPoint) < math.distance(eye, end))
                {
                    end = hit.agentPoint;
                    // Agents are never removed, so their indices are the order they were added in.
                    m_sprites[hit.agent.index].color = new Color(1f, 0.3f, 0.3f);
                }
                m_visionVertices[i + 1] = end;

            }
            m_vision.vertices = m_visionVertices;

        }

        void OnDisable()
        {
            m_simulation.Dispose();
            m_rays.Dispose();
            m_hits.Dispose();
            foreach (Transform child in transform) { Destroy(child.gameObject); }
        }

        #region Scene

        void CreateWalls()
        {
            Sprite square = CreateSprite(false);
            for (int i = 0; i < wallCount; i++)
            {

                // Leave some room in the middle, for the one looking.
                float2 size = m_random.NextFloat2(math.float2(0.6f, 2f), math.float2(1.2f, 7f)), center;
                do { center = m_random.NextFloat2(-k_HalfSize, k_HalfSize); } while (math.length(center) < 5f);

                Transform wall = CreateRenderer("Wall", square, new Color(0.5f, 0.55f, 0.6f)).transform;
                wall.position = (Vector2)center;
                wall.rotation = Quaternion.Euler(0f, 0f, m_random.NextFloat(180f));
                wall.localScale = new Vector3(size.x, size.y, 1f);

                // Its four corners, counter-clockwise.
                m_simulation.AddObstacle(new float3[]
                {
                    wall.TransformPoint(-0.5f, -0.5f, 0f),
                    wall.TransformPoint(0.5f, -0.5f, 0f),
                    wall.TransformPoint(0.5f, 0.5f, 0f),
                    wall.TransformPoint(-0.5f, 0.5f, 0f)
                });

            }
        }

        void CreateAgents()
        {

            Sprite disc = CreateSprite(true);
            m_agents = new AgentId[agentCount];
            m_goals = new float2[agentCount];
            m_sprites = new SpriteRenderer[agentCount];

            AgentSettings settings = AgentSettings.Default;
            settings.maxSpeed = speed * 1.5f;
            settings.neighborDist = 5f;
            settings.timeHorizon = 2f;

            for (int i = 0; i < agentCount; i++)
            {
                settings.radius = settings.radiusObst = i == 0 ? 0.6f : m_random.NextFloat(0.25f, 0.45f);
                float2 position = i == 0 ? math.float2(0f) : m_random.NextFloat2(-k_HalfSize, k_HalfSize);
                m_agents[i] = m_simulation.AddAgent(math.float3(position, 0f), settings);
                m_goals[i] = position;
                m_sprites[i] = CreateRenderer("Agent", disc, Color.white);
                m_sprites[i].transform.localScale = Vector3.one * 2f * settings.radius;
            }

        }

        /// <summary>
        /// A fan, with a triangle between each ray and the next one.
        /// </summary>
        void CreateVision()
        {
            m_visionVertices = new Vector3[rayCount + 1];
            var triangles = new int[rayCount * 3];
            for (int i = 0; i < rayCount; i++)
            {
                triangles[i * 3 + 1] = (i + 1) % rayCount + 1;
                triangles[i * 3 + 2] = i + 1;
            }
            m_vision = new Mesh { vertices = m_visionVertices, triangles = triangles, bounds = new Bounds(Vector3.zero, Vector3.one * 1000f) };
            m_vision.MarkDynamic();

            var vision = new GameObject("Vision");
            vision.transform.SetParent(transform);
            vision.AddComponent<MeshFilter>().sharedMesh = m_vision;
            MeshRenderer renderer = vision.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = new Material(Shader.Find("Sprites/Default")) { color = new Color(1f, 0.85f, 0.3f, 0.3f) };
            renderer.sortingOrder = -1;
        }

        SpriteRenderer CreateRenderer(string name, Sprite sprite, Color color)
        {
            var renderer = new GameObject(name).AddComponent<SpriteRenderer>();
            renderer.transform.SetParent(transform);
            renderer.sprite = sprite;
            renderer.color = color;
            return renderer;
        }

        /// <summary>
        /// A disc or a square of one unit.
        /// </summary>
        static Sprite CreateSprite(bool isDisc)
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float toEdge = 0.5f * size - math.distance(math.float2(x, y) + 0.5f, 0.5f * size);
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, isDisc ? math.saturate(toEdge) : 1f));
                }
            }
            texture.Apply();
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
        }

        #endregion

    }

}
