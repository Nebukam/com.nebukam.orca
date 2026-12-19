using Unity.Mathematics;
using UnityEngine;

namespace Nebukam.ORCA.Samples
{

    /// <summary>
    /// Agents on a circle, all going to the opposite side at the same time, again and again. Everyone has to get through the center.
    /// This one is in 2D, with sprites.
    /// </summary>
    public class ORCARing : MonoBehaviour
    {

        public int agentCount = 120;
        public float agentRadius = 0.5f;
        public float speed = 8f;
        [Tooltip("How long in advance agents avoid each other, in seconds. The longer, the smoother, but being too careful ends up in a jam.")]
        public float timeHorizon = 1.25f;

        ORCASimulation m_simulation;
        AgentId[] m_agents;
        float2[] m_goals;
        Transform[] m_sprites;

        float ringRadius => agentCount * agentRadius * 2.8f / (2f * math.PI);

        void OnEnable()
        {

            // 2D, agents are on the XY plane. It is the default one.
            m_simulation = new ORCASimulation();

            AgentSettings settings = AgentSettings.Default;
            settings.radius = agentRadius;
            settings.maxSpeed = speed * 1.5f;
            settings.neighborDist = 8f * agentRadius;
            settings.timeHorizon = timeHorizon;

            m_agents = new AgentId[agentCount];
            m_goals = new float2[agentCount];
            m_sprites = new Transform[agentCount];

            Sprite disc = CreateDisc();
            var trailMaterial = new Material(Shader.Find("Sprites/Default"));

            for (int i = 0; i < agentCount; i++)
            {

                math.sincos(2f * math.PI * i / agentCount, out float y, out float x);
                float2 position = math.float2(x, y) * ringRadius;

                m_agents[i] = m_simulation.AddAgent(math.float3(position, 0f), settings);
                // Not exactly where they are: perfect symmetry doesn't exist in real life, and gets everyone stuck on the way.
                m_goals[i] = position + (float2)UnityEngine.Random.insideUnitCircle * 0.4f * agentRadius;

                Color color = Color.HSVToRGB((float)i / agentCount, 0.65f, 1f);
                var sprite = new GameObject("Agent").AddComponent<SpriteRenderer>();
                sprite.sprite = disc;
                sprite.color = color;
                sprite.sortingOrder = 1;

                TrailRenderer trail = sprite.gameObject.AddComponent<TrailRenderer>();
                trail.sharedMaterial = trailMaterial;
                trail.time = 1.2f;
                trail.startWidth = 1.2f * agentRadius;
                trail.endWidth = 0f;
                trail.startColor = color * new Color(1f, 1f, 1f, 0.5f);
                trail.endColor = color * new Color(1f, 1f, 1f, 0f);

                m_sprites[i] = sprite.transform;
                m_sprites[i].SetParent(transform);
                m_sprites[i].localScale = Vector3.one * 2f * agentRadius;
                m_sprites[i].position = (Vector2)position;
                trail.Clear();

            }

            Camera.main.orthographicSize = ringRadius * 1.08f;

        }

        void Update()
        {

            // Wait for the step started during the previous frame. It is most likely over since a long time.
            m_simulation.Complete();

            // Once nobody moves anymore, they all go to the other side.
            bool isMoving = false;
            foreach (AgentId agent in m_agents) { isMoving |= math.length(m_simulation.GetVelocity(agent)) > 0.1f; }

            for (int i = 0; i < agentCount; i++)
            {

                if (!isMoving) { m_goals[i] = -m_goals[i]; }

                float3 position = m_simulation.GetPosition(m_agents[i]);
                m_sprites[i].position = position;

                // Go straight to the goal, and slow down when getting close.
                float2 toGoal = m_goals[i] - position.xy;
                float2 velocity = math.normalizesafe(toGoal) * math.min(speed, 2f * math.length(toGoal));
                m_simulation.SetPrefVelocity(m_agents[i], math.float3(velocity, 0f));

            }

            // Start the next step, in the background.
            m_simulation.Schedule(Time.deltaTime);

        }

        void OnDisable()
        {
            m_simulation.Dispose();
            foreach (Transform sprite in m_sprites)
            {
                if (sprite != null) { Destroy(sprite.gameObject); }
            }
        }

        static Sprite CreateDisc()
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float toEdge = 0.5f * size - math.distance(math.float2(x, y) + 0.5f, 0.5f * size);
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, math.saturate(toEdge)));
                }
            }
            texture.Apply();
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
        }

    }

}
