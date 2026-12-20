// Copyright (c) 2021 Timothé Lapetite - nebukam@gmail.com
// 
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
// 
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace Nebukam.ORCA
{

    /// <summary>
    /// A crowd, the obstacles around it, and what makes it move.
    /// <para>
    /// Everything is in native memory and a step is a chain of jobs, which gives two ways of using it:
    /// </para>
    /// <para>
    /// - One agent at a time from the main thread, with the Get and Set methods.
    /// These wait for the running step, if any, so they always see the latest state and are never overwritten.
    /// </para>
    /// <para>
    /// - All at once from your own jobs, with the native arrays. The usual rules of the job system apply:
    /// give <see cref="Schedule"/> the jobs that write to them, and make the ones that read results depend on what it returns.
    /// </para>
    /// </summary>
    public sealed partial class ORCASimulation : IDisposable
    {

        readonly AxisPair m_plane;

        // Agents. Each one has its own slot, recycled after it is removed.
        NativeArray<float3> m_positions;
        NativeArray<float3> m_velocities;
        NativeArray<float3> m_prefVelocities;
        NativeArray<AgentSettings> m_settings;
        NativeArray<float> m_reaches;        // only there to make steps faster, see NeighborSearch
        NativeArray<int> m_versions;         // odd while the slot is in use
        NativeList<int> m_usedSlots;
        NativeArray<int> m_usedSlotsIndices; // where each slot is in the list above
        readonly Stack<int> m_freeSlots = new Stack<int>();
        int m_slotCount;
        bool m_areSlotsDirty;                // some have been used or freed since the last step
        AgentTree m_agentTree;

        // What is running.
        JobHandle m_handle;
        JobHandle m_sort;                    // for the next step, only the simulation has to wait for it
        bool m_isStepScheduled;
        float m_time;                        // not simulated yet

        /// <summary>
        /// The plane agents move on.
        /// </summary>
        public AxisPair plane => m_plane;

        /// <summary>
        /// Whether some jobs have been scheduled and not completed yet.
        /// </summary>
        public bool isRunning { get; private set; }

        public bool isDisposed => !m_positions.IsCreated;

        /// <param name="plane">The plane agents move on: XY for 2D projects, XZ for 3D ones.</param>
        /// <param name="capacity">How many agents to make room for. The simulation grows past that when it has to.</param>
        public ORCASimulation(AxisPair plane = AxisPair.XY, int capacity = 64)
        {
            m_plane = plane;
            m_usedSlots = new NativeList<int>(Allocator.Persistent);
            SetCapacity(math.max(capacity, 1));

            m_obstacles = new NativeList<ObstacleSlot>(Allocator.Persistent);
            m_staticObstacles = new ObstacleTree(false);
            m_dynamicObstacles = new ObstacleTree(true);
        }

        #region Agents

        /// <summary>
        /// Number of agents in the simulation.
        /// </summary>
        public int agentCount => isDisposed ? 0 : m_usedSlots.Length;

        public AgentId AddAgent(float3 position) { return AddAgent(position, AgentSettings.Default); }

        /// <summary>
        /// Add an agent. Until it is given a preferred velocity it has nowhere to go, and only moves to make way for others.
        /// </summary>
        public AgentId AddAgent(float3 position, in AgentSettings settings)
        {
            ThrowIfDisposed();
            Complete();

            int slot = m_freeSlots.Count > 0 ? m_freeSlots.Pop() : m_slotCount++;
            if (slot >= m_positions.Length) { SetCapacity(2 * m_positions.Length); }

            m_positions[slot] = position;
            m_velocities[slot] = default;
            m_prefVelocities[slot] = default;
            m_settings[slot] = settings;
            m_reaches[slot] = 0f;
            m_versions[slot]++;
            m_usedSlotsIndices[slot] = m_usedSlots.Length;
            m_usedSlots.Add(slot);
            m_areSlotsDirty = true;

            return new AgentId(slot, m_versions[slot]);
        }

        public void RemoveAgent(AgentId agent)
        {
            int slot = Access(agent), index = m_usedSlotsIndices[slot], last = m_usedSlots[m_usedSlots.Length - 1];
            m_versions[slot]++;
            m_usedSlots.RemoveAtSwapBack(index);
            m_usedSlotsIndices[last] = index;
            m_freeSlots.Push(slot);
            m_areSlotsDirty = true;
        }

        /// <summary>
        /// Whether that agent was added to this simulation and not removed since.
        /// </summary>
        public bool Exists(AgentId agent)
        {
            return !isDisposed && agent.version != 0 && agent.index < m_slotCount && m_versions[agent.index] == agent.version;
        }

        public float3 GetPosition(AgentId agent) { return m_positions[Access(agent)]; }

        /// <summary>
        /// Move an agent yourself, whether to teleport it or to update its elevation.
        /// </summary>
        public void SetPosition(AgentId agent, float3 position) { m_positions[Access(agent)] = position; }

        /// <summary>
        /// The velocity found by the last step, that avoids collisions.
        /// </summary>
        public float3 GetVelocity(AgentId agent) { return m_velocities[Access(agent)]; }

        /// <summary>
        /// Set the velocity an agent currently has, which is what others anticipate. Each step replaces it, so this is for agents
        /// that aren't moved by the simulation, or for the ones that shouldn't start from a standstill.
        /// </summary>
        public void SetVelocity(AgentId agent, float3 velocity) { m_velocities[Access(agent)] = velocity; }

        public float3 GetPrefVelocity(AgentId agent) { return m_prefVelocities[Access(agent)]; }

        /// <summary>
        /// Set the velocity an agent would have if it was alone, typically towards its goal.
        /// It is kept until you change it.
        /// </summary>
        public void SetPrefVelocity(AgentId agent, float3 velocity) { m_prefVelocities[Access(agent)] = velocity; }

        public AgentSettings GetSettings(AgentId agent) { return m_settings[Access(agent)]; }

        public void SetSettings(AgentId agent, in AgentSettings settings) { m_settings[Access(agent)] = settings; }

        /// <summary>
        /// Positions of all the agents, at <see cref="AgentId.index"/>. Removed agents leave unused items behind them.
        /// <para>
        /// As for all the other arrays, get it again after adding agents rather than keeping it: it may have been replaced by a larger one.
        /// </para>
        /// </summary>
        public NativeArray<float3> positions => UsedPart(m_positions);

        /// <summary>
        /// Velocities of all the agents during the last step, at <see cref="AgentId.index"/>.
        /// </summary>
        public NativeArray<float3> velocities => UsedPart(m_velocities);

        /// <summary>
        /// Velocities all the agents would like to have, at <see cref="AgentId.index"/>.
        /// </summary>
        public NativeArray<float3> prefVelocities => UsedPart(m_prefVelocities);

        /// <summary>
        /// Settings of all the agents, at <see cref="AgentId.index"/>.
        /// </summary>
        public NativeArray<AgentSettings> settings => UsedPart(m_settings);

        /// <summary>
        /// The slots that have been used so far, which is all there is to see from outside.
        /// </summary>
        NativeArray<T> UsedPart<T>(NativeArray<T> array) where T : unmanaged
        {
            ThrowIfDisposed();
            return array.GetSubArray(0, m_slotCount);
        }

        /// <summary>
        /// Get ready to read or write something about an agent.
        /// </summary>
        int Access(AgentId agent)
        {
            ThrowIfDisposed();
            if (isRunning) { Complete(); }
            if (!Exists(agent)) { throw new ArgumentException($"{agent} isn't part of this simulation, or not anymore."); }
            return agent.index;
        }

        void SetCapacity(int capacity)
        {
            Resize(ref m_positions, capacity);
            Resize(ref m_velocities, capacity);
            Resize(ref m_prefVelocities, capacity);
            Resize(ref m_settings, capacity);
            Resize(ref m_reaches, capacity);
            Resize(ref m_versions, capacity);
            Resize(ref m_usedSlotsIndices, capacity);
        }

        static void Resize<T>(ref NativeArray<T> array, int length) where T : unmanaged
        {
            var resized = new NativeArray<T>(length, Allocator.Persistent);
            if (array.IsCreated)
            {
                NativeArray<T>.Copy(array, resized, array.Length);
                array.Dispose();
            }
            array = resized;
        }

        #endregion

        #region Steps

        /// <summary>
        /// Start a step in the background. Results are available after <see cref="Complete"/>, or a successful <see cref="TryComplete"/>.
        /// <para>
        /// If the previous step isn't completed yet, nothing is scheduled: the time is only kept for the next one to catch up.
        /// </para>
        /// </summary>
        /// <param name="deltaTime">Duration of the step. Nothing moves if it is zero.</param>
        /// <param name="dependsOn">Jobs to wait for, typically the ones writing to <see cref="prefVelocities"/>.</param>
        /// <returns>What jobs reading the results have to depend on.</returns>
        public JobHandle Schedule(float deltaTime, JobHandle dependsOn = default)
        {

            ThrowIfDisposed();

            m_time += deltaTime;
            if (m_isStepScheduled)
            {
                // Nothing is scheduled, but these jobs still have to be waited for like the ones of any other step.
                m_handle = JobHandle.CombineDependencies(m_handle, dependsOn);
                return m_handle;
            }

            float stepTime = m_time;
            m_time = 0f;
            m_isStepScheduled = true;

            dependsOn = JobHandle.CombineDependencies(m_handle, m_sort, dependsOn);
            if (stepTime <= 0f || agentCount == 0) { return Started(dependsOn); }

            JobHandle agentsAreReady = ScheduleAgentTree(false, dependsOn);

            // Prepare the next step at the same time. It is scheduled before the rest to be picked up first,
            // as it can only use a single thread.
            m_sort = m_agentTree.ScheduleSort(agentCount, agentsAreReady);

            return Started(new SolveJob
            {
                plane = m_plane,
                deltaTime = stepTime,
                agents = m_agentTree.GetView(agentCount),
                staticObstacles = m_staticObstacles.view,
                dynamicObstacles = m_dynamicObstacles.view,
                settings = m_settings,
                prefVelocities = m_prefVelocities,
                positions = m_positions,
                velocities = m_velocities,
                reaches = m_reaches
            }.Schedule(BoxTree.BlockCount(agentCount), 1, JobHandle.CombineDependencies(agentsAreReady, ScheduleObstacleTrees(dependsOn))));

        }

        /// <summary>
        /// Wait for everything that has been scheduled.
        /// </summary>
        public void Complete()
        {
            // In that order: the main thread helps with what it is waiting for, and the sort can't be shared.
            m_handle.Complete();
            m_sort.Complete();
            m_handle = default;
            m_sort = default;
            m_isStepScheduled = false;
            isRunning = false;
        }

        /// <summary>
        /// Complete what has been scheduled, only if it doesn't require waiting.
        /// </summary>
        /// <returns>Whether something has been completed. False if nothing was scheduled.</returns>
        public bool TryComplete()
        {
            if (!isRunning || !m_handle.IsCompleted || !m_sort.IsCompleted) { return false; }
            Complete();
            return true;
        }

        /// <summary>
        /// Do a step and wait for it.
        /// </summary>
        public void Run(float deltaTime)
        {
            Complete();
            Schedule(deltaTime);
            Complete();
        }

        JobHandle ScheduleAgentTree(bool wholeBodies, JobHandle dependsOn)
        {
            NativeArray<int>? newSlots = m_areSlotsDirty ? m_usedSlots.AsArray() : (NativeArray<int>?)null;
            m_areSlotsDirty = false;
            return m_agentTree.Schedule(
                m_plane, agentCount, newSlots, m_positions, m_velocities, m_settings, wholeBodies, dependsOn);
        }

        JobHandle Started(JobHandle handle)
        {
            m_handle = handle;
            isRunning = true;
            JobHandle.ScheduleBatchedJobs();
            return handle;
        }

        #endregion

        void ThrowIfDisposed()
        {
            if (isDisposed) { throw new ObjectDisposedException(nameof(ORCASimulation)); }
        }

        /// <summary>
        /// Wait for what is running and free all the memory. Has to be called once you are done with the simulation.
        /// </summary>
        public void Dispose()
        {

            if (isDisposed) { return; }
            Complete();

            m_positions.Dispose();
            m_velocities.Dispose();
            m_prefVelocities.Dispose();
            m_settings.Dispose();
            m_reaches.Dispose();
            m_versions.Dispose();
            m_usedSlots.Dispose();
            m_usedSlotsIndices.Dispose();
            m_agentTree.Dispose();

            for (int i = 0; i < m_obstacles.Length; i++)
            {
                if (m_obstacles[i].points.IsCreated) { m_obstacles[i].points.Dispose(); }
            }
            m_obstacles.Dispose();
            m_staticObstacles.Dispose();
            m_dynamicObstacles.Dispose();

        }

    }

}
