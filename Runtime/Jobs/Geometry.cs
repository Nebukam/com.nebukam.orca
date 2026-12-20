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

using System.Runtime.CompilerServices;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA
{

    internal static class Geometry
    {

        /// <summary>
        /// What is small enough to be a rounding error, in the maths of the RVO2 library.
        /// </summary>
        public const float k_Epsilon = 0.00001f;

        /// <summary>
        /// Positive when b is counter-clockwise from a, zero when they are parallel.
        /// </summary>
        public static float Det(float2 a, float2 b)
        {
            return a.x * b.y - a.y * b.x;
        }

        /// <summary>
        /// Positive when the point is on the left of the line going from a to b.
        /// </summary>
        public static float LeftOf(float2 a, float2 b, float2 point)
        {
            return Det(a - point, b - a);
        }

        public static float DistanceSqToSegment(float2 a, float2 b, float2 point)
        {
            float2 ab = b - a;
            return distancesq(point, a + ab * saturate(dot(point - a, ab) / lengthsq(ab)));
        }

        /// <summary>
        /// Whether something is in the way of whoever is aware of these layers, between these elevations:
        /// it has to be on one of the layers, and they have to overlap vertically.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsInTheWay(uint layers, float bottom, float top, uint awareOf, float low, float high)
        {
            return (layers & awareOf) != 0 && bottom <= high && top >= low;
        }

        /// <summary>
        /// Zero unless every component is an actual number.
        /// </summary>
        public static float2 ZeroIfNotFinite(float2 v)
        {
            // Not isfinite() : with fast maths the compiler is free to assume it is always true.
            return all((asuint(v) & 0x7F800000u) != 0x7F800000u) ? v : float2(0f);
        }

    }

}
