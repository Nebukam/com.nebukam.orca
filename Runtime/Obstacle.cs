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

namespace Nebukam.ORCA
{

    /// <summary>
    /// Handle to an obstacle, valid until that obstacle is removed.
    /// The default value never refers to an obstacle.
    /// </summary>
    public readonly struct ObstacleId : IEquatable<ObstacleId>
    {

        internal readonly int index;
        internal readonly int version;

        internal ObstacleId(int index, int version)
        {
            this.index = index;
            this.version = version;
        }

        public bool Equals(ObstacleId other) { return index == other.index && version == other.version; }
        public override bool Equals(object obj) { return obj is ObstacleId other && Equals(other); }
        public override int GetHashCode() { return unchecked(index * 397 ^ version); }
        public override string ToString() { return version == 0 ? "Obstacle(none)" : $"Obstacle({index}:{version})"; }

        public static bool operator ==(ObstacleId a, ObstacleId b) { return a.Equals(b); }
        public static bool operator !=(ObstacleId a, ObstacleId b) { return !a.Equals(b); }

    }

    /// <summary>
    /// What an obstacle is made of, besides its points. Start from <see cref="Default"/> rather than from an empty one.
    /// </summary>
    [Serializable]
    public struct ObstacleSettings
    {

        /// <summary>
        /// Layers this obstacle occupies. Agents and raycasts ignoring all of them go through.
        /// </summary>
        public ORCALayer layerOccupation;
        /// <summary>
        /// Whether agents and raycasts see this obstacle at all. Has precedence over layers.
        /// </summary>
        public bool collisionEnabled;
        /// <summary>
        /// Distance agents keep from the line, in addition to their own <see cref="AgentSettings.radiusObst"/>.
        /// Raycasts don't account for it, they hit the line itself.
        /// </summary>
        public float thickness;
        /// <summary>
        /// Height of the obstacle, starting from its baseline.
        /// </summary>
        public float height;
        /// <summary>
        /// Elevation of the obstacle: Z on the XY plane, Y on the XZ plane.
        /// The elevation of the points themselves is ignored.
        /// </summary>
        public float baseline;
        /// <summary>
        /// When true the points are an open path instead of a closed polygon: the last one isn't linked back to the first.
        /// </summary>
        public bool edge;

        public static ObstacleSettings Default => new ObstacleSettings
        {
            layerOccupation = ORCALayer.ANY,
            collisionEnabled = true,
            thickness = 0f,
            height = 1f,
            baseline = 0f,
            edge = false
        };

    }

}
