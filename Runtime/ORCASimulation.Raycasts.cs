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
using Unity.Collections;
using Unity.Jobs;

namespace Nebukam.ORCA
{

    public sealed partial class ORCASimulation
    {

        /// <summary>
        /// Cast many rays in the background. Results can be read after <see cref="Complete"/>,
        /// or by jobs depending on the returned handle.
        /// <para>
        /// Rays see everything as it is at that point, or as it will be at the end of the step if one is running.
        /// </para>
        /// </summary>
        /// <param name="hits">What each ray hit. Has to be as long as rays.</param>
        /// <param name="dependsOn">Jobs to wait for, typically the ones writing to rays.</param>
        public JobHandle ScheduleRaycasts(NativeArray<ORCARaycast> rays, NativeArray<ORCARaycastHit> hits, JobHandle dependsOn = default)
        {

            ThrowIfDisposed();
            if (rays.Length != hits.Length) { throw new ArgumentException($"There are {rays.Length} rays and {hits.Length} hits."); }

            dependsOn = JobHandle.CombineDependencies(m_handle, m_sort, dependsOn);

            // Agents moved since the tree was built for the last step.
            JobHandle isReady = JobHandle.CombineDependencies(ScheduleAgentTree(true, dependsOn), ScheduleObstacleTrees(dependsOn));

            return Started(new RaycastJob
            {
                plane = m_plane,
                agents = m_agentTree.GetView(agentCount),
                staticObstacles = m_staticObstacles.view,
                dynamicObstacles = m_dynamicObstacles.view,
                agentVersions = m_versions,
                obstacles = m_obstacles.AsArray(),
                rays = rays,
                hits = hits
            }.Schedule(rays.Length, 16, isReady));

        }

    }

}
