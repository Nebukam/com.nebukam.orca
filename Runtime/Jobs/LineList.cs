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
    /// A constraint on the velocity of an agent: it has to be on the left of that line.
    /// </summary>
    internal struct ORCALine
    {
        public float2 point;
        public float2 dir;
    }

    /// <summary>
    /// Four lines at once.
    /// </summary>
    internal struct ORCALine4
    {

        public float4 pointX, pointY;
        public float4 dirX, dirY;

        /// <summary>
        /// How far a velocity is on the wrong side of each line. Negative or zero when it is on the right one.
        /// </summary>
        public float4 Violation(float2 velocity)
        {
            return dirX * (pointY - velocity.y) - dirY * (pointX - velocity.x);
        }

    }

    /// <summary>
    /// The constraints on the velocity of an agent. They are stored component by component to be processed four at a time.
    /// </summary>
    internal unsafe struct LineList
    {

        const int k_ComponentCount = 4;

        readonly Allocator m_allocator;
        float* m_components;
        int m_capacity; // per component

        public int length { get; private set; }

        public LineList(int capacity, Allocator allocator)
        {
            m_allocator = allocator;
            m_components = null;
            m_capacity = 0;
            length = 0;
            Reserve(capacity);
        }

        public ORCALine this[int index]
        {
            get
            {
                float* c = m_components + index;
                return new ORCALine { point = float2(c[0], c[m_capacity]), dir = float2(c[2 * m_capacity], c[3 * m_capacity]) };
            }
        }

        /// <summary>
        /// The line at this index and the three after it. What is past the end of the list is unspecified, but safe to read.
        /// </summary>
        public ORCALine4 GetFour(int index)
        {
            float* c = m_components + index;
            return new ORCALine4
            {
                pointX = *(float4*)c,
                pointY = *(float4*)(c + m_capacity),
                dirX = *(float4*)(c + 2 * m_capacity),
                dirY = *(float4*)(c + 3 * m_capacity)
            };
        }

        public void Clear() { length = 0; }

        public void Add(in ORCALine line)
        {
            Reserve(length + 1);
            float* c = m_components + length;
            c[0] = line.point.x;
            c[m_capacity] = line.point.y;
            c[2 * m_capacity] = line.dir.x;
            c[3 * m_capacity] = line.dir.y;
            length++;
        }

        /// <param name="count">How many of these to add, the first ones.</param>
        public void AddFour(in ORCALine4 lines, int count = 4)
        {
            Reserve(length + count);
            float* c = m_components + length;
            *(float4*)c = lines.pointX;
            *(float4*)(c + m_capacity) = lines.pointY;
            *(float4*)(c + 2 * m_capacity) = lines.dirX;
            *(float4*)(c + 3 * m_capacity) = lines.dirY;
            length += count;
        }

        /// <summary>
        /// Make sure there is room for that many lines, and for three more so there are always four to read and write.
        /// </summary>
        void Reserve(int count)
        {
            if (count + 3 <= m_capacity) { return; }

            int capacity = ceilpow2(count + 3);
            float* components = (float*)UnsafeUtility.Malloc(
                k_ComponentCount * capacity * sizeof(float), UnsafeUtility.AlignOf<float4>(), m_allocator);

            for (int i = 0; i < k_ComponentCount && length > 0; i++)
            {
                UnsafeUtility.MemCpy(components + i * capacity, m_components + i * m_capacity, length * sizeof(float));
            }
            if (m_components != null) { UnsafeUtility.Free(m_components, m_allocator); }

            m_components = components;
            m_capacity = capacity;
        }

    }

}
