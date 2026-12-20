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

using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA
{

    /// <summary>
    /// Points to sort, wherever they come from.
    /// </summary>
    internal interface IPoints
    {
        float2 this[int index] { get; }
    }

    /// <summary>
    /// Sorts points along a Hilbert curve, a line that goes through a whole square without ever jumping:
    /// what is close on the curve is close on the plane.
    /// </summary>
    internal unsafe struct HilbertSort
    {

        const int k_Resolution = 0xFFFF;
        const int k_DigitBits = 11, k_DigitCount = 1 << k_DigitBits, k_DigitMask = k_DigitCount - 1;

        // Position on the curve in the higher half, index of the point in the lower half.
        NativeArray<ulong> m_keys;
        NativeArray<ulong> m_sorted;
        readonly int m_count;
        float2 m_origin;
        float m_scale;

        /// <summary>
        /// Length the two arrays should have: points are set four at a time, there may be some past the end.
        /// </summary>
        public static int BufferLength(int count) { return count + 3; }

        public HilbertSort(int count, NativeArray<ulong> bufferA, NativeArray<ulong> bufferB)
        {
            m_count = count;
            m_keys = bufferA;
            m_sorted = bufferB;
            m_origin = 0f;
            m_scale = 0f;
        }

        /// <summary>
        /// Sort as many of these points as said when creating this. The indexer tells where each of them ended.
        /// </summary>
        public void Run<TPoints>(ref TPoints points) where TPoints : struct, IPoints
        {

            float2 low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < m_count; i++)
            {
                float2 point = points[i];
                low = min(low, point);
                high = max(high, point);
            }
            SetBounds(low, high);

            for (int i = 0; i < m_count; i += 4)
            {
                // Past the end, repeat the last one.
                int4 at = min(i + int4(0, 1, 2, 3), m_count - 1);
                float2 a = points[at.x], b = points[at.y], c = points[at.z], d = points[at.w];
                SetFour(i, float4(a.x, b.x, c.x, d.x), float4(a.y, b.y, c.y, d.y));
            }

            SortKeys();

        }

        /// <summary>
        /// The area that contains all the points. Has to be called before setting them.
        /// </summary>
        void SetBounds(float2 min, float2 max)
        {
            m_origin = min;
            m_scale = k_Resolution / math.max(cmax(max - min), 1e-6f);
        }

        void SetFour(int index, float4 x, float4 y)
        {
            uint4 px = (uint4)clamp((x - m_origin.x) * m_scale, 0f, k_Resolution);
            uint4 py = (uint4)clamp((y - m_origin.y) * m_scale, 0f, k_Resolution);
            uint4 position = 0;

            // From the largest quadrant to the smallest: which one is it in, and how is the curve oriented in there.
            for (int bit = 15; bit >= 0; bit--)
            {
                uint4 right = (px >> bit) & 1, top = (py >> bit) & 1;
                position = (position << 2) | ((3 * right) ^ top);

                uint4 flip = (right & ~top & 1) * (uint)k_Resolution;
                px ^= flip;
                py ^= flip;

                uint4 swap = (px ^ py) & ((top ^ 1) * 0xFFFFFFFF);
                px ^= swap;
                py ^= swap;
            }

            for (int lane = 0; lane < 4; lane++) { m_keys[index + lane] = (ulong)position[lane] << 32 | (uint)(index + lane); }
        }

        /// <summary>
        /// Once sorted, which point is at that place.
        /// </summary>
        public int this[int place] => (int)(uint)m_sorted[place];

        /// <summary>
        /// Radix sort, three digits of 11 bits.
        /// </summary>
        void SortKeys()
        {

            ulong* a = (ulong*)m_keys.GetUnsafePtr(), b = (ulong*)m_sorted.GetUnsafePtr();

            int* starts = stackalloc int[3 * k_DigitCount];
            UnsafeUtility.MemClear(starts, 3 * k_DigitCount * sizeof(int));
            int* low = starts, mid = low + k_DigitCount, high = mid + k_DigitCount;

            for (int i = 0; i < m_count; i++)
            {
                uint position = (uint)(a[i] >> 32);
                low[position & k_DigitMask]++;
                mid[position >> k_DigitBits & k_DigitMask]++;
                high[position >> 2 * k_DigitBits]++;
            }

            int lowSum = 0, midSum = 0, highSum = 0;
            for (int i = 0; i < k_DigitCount; i++)
            {
                int l = low[i], m = mid[i], h = high[i];
                low[i] = lowSum;
                mid[i] = midSum;
                high[i] = highSum;
                lowSum += l;
                midSum += m;
                highSum += h;
            }

            for (int i = 0; i < m_count; i++) { b[low[(uint)(a[i] >> 32) & k_DigitMask]++] = a[i]; }
            for (int i = 0; i < m_count; i++) { a[mid[(uint)(b[i] >> 32) >> k_DigitBits & k_DigitMask]++] = b[i]; }
            for (int i = 0; i < m_count; i++) { b[high[(uint)(a[i] >> 32) >> 2 * k_DigitBits]++] = a[i]; }

        }

    }

}
