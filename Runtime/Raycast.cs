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
using Unity.Mathematics;

namespace Nebukam.ORCA
{

    /// <summary>
    /// Defines which type of object a raycast should include in its checks.
    /// </summary>
    [Flags]
    public enum RaycastFilter
    {
        NONE = 0,
        AGENTS = 1,
        OBSTACLE_STATIC = 2,
        OBSTACLE_DYNAMIC = 4,
        OBSTACLES = OBSTACLE_STATIC | OBSTACLE_DYNAMIC,
        ANY = AGENTS | OBSTACLES
    }

    /// <summary>
    /// A ray to cast in a simulation. It travels flat, at the elevation of its origin.
    /// </summary>
    [Serializable]
    public struct ORCARaycast
    {

        public float3 origin;
        /// <summary>
        /// Doesn't need to be normalized. Its elevation is ignored.
        /// </summary>
        public float3 direction;
        /// <summary>
        /// Anything beyond that distance is ignored.
        /// </summary>
        public float distance;
        /// <summary>
        /// Which type of object to check.
        /// </summary>
        public RaycastFilter filter;
        /// <summary>
        /// Layers to go through.
        /// </summary>
        public ORCALayer layerIgnore;
        /// <summary>
        /// Whether to also hit things from behind: obstacles on the side agents can walk through,
        /// and the agent the ray starts in, if any.
        /// </summary>
        public bool twoSided;

        public ORCARaycast(float3 origin, float3 direction, float distance, RaycastFilter filter = RaycastFilter.ANY)
        {
            this.origin = origin;
            this.direction = direction;
            this.distance = distance;
            this.filter = filter;
            layerIgnore = ORCALayer.NONE;
            twoSided = false;
        }

    }

    /// <summary>
    /// The closest agent and the closest obstacle hit by a ray. Both are reported, whichever came first.
    /// </summary>
    public struct ORCARaycastHit
    {

        /// <summary>
        /// The agent hit by the ray, if any.
        /// </summary>
        public AgentId agent;
        public float3 agentPoint;

        /// <summary>
        /// The obstacle hit by the ray, if any.
        /// </summary>
        public ObstacleId obstacle;
        public float3 obstaclePoint;

        public bool hitAgent => agent != default;
        public bool hitObstacle => obstacle != default;
        public bool anyHit => hitAgent || hitObstacle;

    }

}
