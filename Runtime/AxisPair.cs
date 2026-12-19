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

using Unity.Mathematics;

namespace Nebukam.ORCA
{

    /// <summary>
    /// The plane agents move on. The axis left out is elevation: the simulation never changes it,
    /// and only uses it to tell which agents and obstacles overlap vertically.
    /// </summary>
    public enum AxisPair
    {
        /// <summary>2D projects. Elevation is Z.</summary>
        XY = 0,
        /// <summary>3D projects. Elevation is Y.</summary>
        XZ = 1
    }

    internal static class AxisPairExtensions
    {

        public static float2 Flatten(this AxisPair plane, float3 v)
        {
            return plane == AxisPair.XY ? v.xy : v.xz;
        }

        public static float Elevation(this AxisPair plane, float3 v)
        {
            return plane == AxisPair.XY ? v.z : v.y;
        }

        public static float3 Lift(this AxisPair plane, float2 v, float elevation)
        {
            return plane == AxisPair.XY ? new float3(v, elevation) : new float3(v.x, elevation, v.y);
        }

    }

}
