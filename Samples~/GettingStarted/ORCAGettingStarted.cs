using Unity.Mathematics;
using UnityEngine;

namespace Nebukam.ORCA.Samples
{

    /// <summary>
    /// Characters following a target around walls. This is the simplest way of using a simulation:
    /// there is one agent for each character, and everything is done from Update.
    /// Move, duplicate or delete characters and walls in the scene before playing, they are all taken into account.
    /// <para>
    /// Characters only go straight to the target, so a wall can hold them back until it moves. Going around takes some pathfinding.
    /// </para>
    /// </summary>
    public class ORCAGettingStarted : MonoBehaviour
    {

        public Transform target;
        [Tooltip("Turn it off to drag the target yourself, in the scene view.")]
        public bool moveTarget = true;
        [Tooltip("The parent of all the characters.")]
        public Transform characters;
        [Tooltip("The parent of all the walls, which are scaled cubes.")]
        public Transform walls;
        public float speed = 4f;

        ORCASimulation m_simulation;
        AgentId[] m_agents;

        void OnEnable()
        {

            // Characters walk on the ground, which is the XZ plane.
            m_simulation = new ORCASimulation(AxisPair.XZ);

            AgentSettings settings = AgentSettings.Default;
            settings.radius = 0.5f;
            settings.radiusObst = 0.5f;
            settings.maxSpeed = speed * 1.5f; // they can hurry when someone is in the way
            settings.neighborDist = 6f;
            settings.timeHorizon = 2f;

            m_agents = new AgentId[characters.childCount];
            for (int i = 0; i < m_agents.Length; i++)
            {
                m_agents[i] = m_simulation.AddAgent(characters.GetChild(i).position, settings);
            }

            // The four corners of each wall, counter-clockwise when seen from above.
            foreach (Transform wall in walls)
            {
                m_simulation.AddObstacle(new float3[]
                {
                    wall.TransformPoint(-0.5f, 0f, -0.5f),
                    wall.TransformPoint(0.5f, 0f, -0.5f),
                    wall.TransformPoint(0.5f, 0f, 0.5f),
                    wall.TransformPoint(-0.5f, 0f, 0.5f)
                });
            }

        }

        void Update()
        {

            if (moveTarget) { target.position = new Vector3(Mathf.Cos(Time.time * 0.45f) * 11f, 0f, Mathf.Sin(Time.time * 0.7f) * 7f); }

            // Wait for the step started during the previous frame. It is most likely over since a long time.
            m_simulation.Complete();

            for (int i = 0; i < m_agents.Length; i++)
            {

                Transform character = characters.GetChild(i);
                character.position = m_simulation.GetPosition(m_agents[i]);

                Vector3 velocity = m_simulation.GetVelocity(m_agents[i]);
                if (velocity.magnitude > 0.2f)
                {
                    character.rotation = Quaternion.Slerp(character.rotation, Quaternion.LookRotation(velocity), 10f * Time.deltaTime);
                }

                // What it would do if it was alone: go straight to the target, and slow down when getting close.
                Vector3 toTarget = target.position - character.position;
                m_simulation.SetPrefVelocity(m_agents[i], Vector3.ClampMagnitude(toTarget, speed));

            }

            // Start the next step, in the background.
            m_simulation.Schedule(Time.deltaTime);

        }

        void OnDisable()
        {
            m_simulation.Dispose();
        }

    }

}
