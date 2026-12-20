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
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace Nebukam.ORCA
{

    public sealed partial class ORCASimulation
    {

        NativeList<ObstacleSlot> m_obstacles;
        readonly Stack<int> m_freeObstacles = new Stack<int>();
        ObstacleTree m_staticObstacles;
        ObstacleTree m_dynamicObstacles;

        /// <summary>
        /// Number of obstacles in the simulation, both static and dynamic.
        /// </summary>
        public int obstacleCount => isDisposed ? 0 : m_obstacles.Length - m_freeObstacles.Count;

        public ObstacleId AddObstacle(ReadOnlySpan<float3> points, bool isDynamic = false)
        {
            return AddObstacle(points, ObstacleSettings.Default, isDynamic);
        }

        /// <summary>
        /// Add a polygon, or a path if <see cref="ObstacleSettings.edge"/> is set.
        /// <para>
        /// Seen from above, points of a solid obstacle go counter-clockwise. Clockwise makes it inside out: agents can't leave it.
        /// Two points make a wall that works from both sides, while a path only blocks agents coming from its right.
        /// </para>
        /// </summary>
        /// <param name="isDynamic">
        /// Static and dynamic obstacles behave the same, but changing one means processing all the others of its kind again.
        /// Keep the ones that change often away from the rest of the scenery.
        /// </param>
        public ObstacleId AddObstacle(ReadOnlySpan<float3> points, in ObstacleSettings settings, bool isDynamic = false)
        {
            ThrowIfDisposed();
            Complete();

            bool isNew = m_freeObstacles.Count == 0;
            int slot = isNew ? m_obstacles.Length : m_freeObstacles.Pop();
            if (isNew) { m_obstacles.Add(default); }

            ref ObstacleSlot obstacle = ref m_obstacles.ElementAt(slot);
            obstacle.version++;
            obstacle.isDynamic = isDynamic;
            obstacle.settings = settings;
            obstacle.points = new UnsafeList<float2>(points.Length, Allocator.Persistent);
            SetPoints(ref obstacle, points);

            return new ObstacleId(slot, obstacle.version);
        }

        public void RemoveObstacle(ObstacleId id)
        {
            ref ObstacleSlot obstacle = ref Access(id);
            SetDirty(obstacle);
            obstacle.version++;
            obstacle.points.Dispose();
            m_freeObstacles.Push(id.index);
        }

        /// <summary>
        /// Whether that obstacle was added to this simulation and not removed since.
        /// </summary>
        public bool Exists(ObstacleId id)
        {
            return !isDisposed && id.version != 0 && id.index < m_obstacles.Length && m_obstacles[id.index].version == id.version;
        }

        /// <summary>
        /// Move or reshape an obstacle. There can be more or less points than before.
        /// <para>
        /// Agents see where an obstacle is, not where it is going: they don't get out of the way of one that moves, however slow it is.
        /// For something they should make way for, use an agent that isn't moved by the simulation, see <see cref="AgentSettings.navigationEnabled"/>.
        /// </para>
        /// </summary>
        public void SetObstaclePoints(ObstacleId id, ReadOnlySpan<float3> points) { SetPoints(ref Access(id), points); }

        public ObstacleSettings GetObstacleSettings(ObstacleId id) { return Access(id).settings; }

        public void SetObstacleSettings(ObstacleId id, in ObstacleSettings settings)
        {
            ref ObstacleSlot obstacle = ref Access(id);
            obstacle.settings = settings;
            SetDirty(obstacle);
        }

        void SetPoints(ref ObstacleSlot obstacle, ReadOnlySpan<float3> points)
        {
            obstacle.points.Clear();
            for (int i = 0; i < points.Length; i++) { obstacle.points.Add(m_plane.Flatten(points[i])); }
            SetDirty(obstacle);
        }

        void SetDirty(in ObstacleSlot obstacle)
        {
            if (obstacle.isDynamic) { m_dynamicObstacles.isDirty = true; }
            else { m_staticObstacles.isDirty = true; }
        }

        ref ObstacleSlot Access(ObstacleId id)
        {
            ThrowIfDisposed();
            if (isRunning) { Complete(); }
            if (!Exists(id)) { throw new ArgumentException($"{id} isn't part of this simulation, or not anymore."); }
            return ref m_obstacles.ElementAt(id.index);
        }

        JobHandle ScheduleObstacleTrees(JobHandle dependsOn)
        {
            NativeArray<ObstacleSlot> obstacles = m_obstacles.AsArray();
            return JobHandle.CombineDependencies(
                m_staticObstacles.Schedule(obstacles, dependsOn),
                m_dynamicObstacles.Schedule(obstacles, dependsOn));
        }

    }

}
