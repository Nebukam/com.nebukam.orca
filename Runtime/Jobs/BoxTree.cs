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
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA
{

    /// <summary>
    /// Four boxes, laid out so they can be tested all at once.
    /// </summary>
    internal struct Box4
    {

        /// <summary>
        /// Far enough to never be reached, small enough for its square to still be a float.
        /// </summary>
        public const float k_Far = 1e18f;

        /// <summary>
        /// The furthest a query can look. It has to stay way below <see cref="k_Far"/>, for what is there to never be found.
        /// </summary>
        public const float k_MaxRange = 1e15f;

        public float4 minX, minY, maxX, maxY;

        /// <summary>
        /// Four boxes nothing can be in: their min is above their max.
        /// </summary>
        public static Box4 Empty => new Box4 { minX = k_Far, minY = k_Far, maxX = -k_Far, maxY = -k_Far };

        public void Set(int lane, float2 min, float2 max)
        {
            minX[lane] = min.x;
            minY[lane] = min.y;
            maxX[lane] = max.x;
            maxY[lane] = max.y;
        }

        /// <summary>
        /// Squared distance between another box and each of these, 0 if they overlap.
        /// </summary>
        public float4 DistanceSq(float2 min, float2 max)
        {
            float4 x = math.max(0f, math.max(minX - max.x, min.x - maxX));
            float4 y = math.max(0f, math.max(minY - max.y, min.y - maxY));
            return x * x + y * y;
        }

    }

    /// <summary>
    /// Something looking for items in a <see cref="BoxTree"/>.
    /// </summary>
    internal interface IBoxQuery
    {

        /// <summary>
        /// Boxes costing that much or more are skipped. It can go down along the way, as better results are found.
        /// </summary>
        float limit { get; }

        /// <summary>
        /// The cost no item can be under in each of these boxes, typically a distance.
        /// </summary>
        float4 Cost(in Box4 boxes);

        /// <summary>
        /// Check the BoxTree.k_LeafSize items starting from leaf * BoxTree.k_LeafSize. The last leaf may be incomplete.
        /// </summary>
        void Visit(int leaf);

    }

    /// <summary>
    /// Tree of boxes over a list of items, sorted so that what is close on the plane is close in the list.
    /// Every 8 items make a leaf, every 4 leaves make a node, every 4 nodes make a node of the next level, until there is only one.
    /// Its shape only depends on the number of items: there are no links to store, nothing to balance,
    /// and it isn't any deeper when all the items are at the same spot.
    /// </summary>
    internal unsafe struct BoxTree
    {

        public const int k_LeafSize = 8;
        /// <summary>
        /// Number of items under one node of the first level.
        /// </summary>
        public const int k_BlockSize = 4 * k_LeafSize;

        const int k_MaxLevels = 16;
        const int k_MaxPending = 3 * k_MaxLevels + 1;

        NativeArray<Box4> m_nodes;
        int m_levelCount;
        fixed int m_levels[k_MaxLevels + 1]; // index of the first node of each level, starting from the leaves' side

        public BoxTree(NativeArray<Box4> nodes, int itemCount)
        {
            m_nodes = nodes;
            m_levelCount = 0;
            m_levels[0] = 0;

            int width = BlockCount(itemCount);
            while (width > 0)
            {
                m_levels[m_levelCount + 1] = m_levels[m_levelCount] + width;
                m_levelCount++;
                width = width > 1 ? (width + 3) / 4 : 0;
            }
        }

        /// <summary>
        /// Number of nodes on the first level.
        /// </summary>
        public static int BlockCount(int itemCount)
        {
            return (itemCount + k_BlockSize - 1) / k_BlockSize;
        }

        public static int NodeCount(int itemCount)
        {
            var tree = new BoxTree(default, itemCount);
            return tree.m_levels[tree.m_levelCount];
        }

        /// <summary>
        /// Deduce every level from the one before, the first one being already filled.
        /// </summary>
        public void BuildUpperLevels()
        {
            for (int level = 1; level < m_levelCount; level++)
            {
                int first = m_levels[level], firstChild = m_levels[level - 1], childCount = first - firstChild;
                for (int i = 0; i < childCount; i += 4)
                {
                    Box4 node = Box4.Empty;
                    for (int lane = 0; lane < 4 && i + lane < childCount; lane++)
                    {
                        Box4 child = m_nodes[firstChild + i + lane];
                        node.Set(lane,
                            float2(cmin(child.minX), cmin(child.minY)),
                            float2(cmax(child.maxX), cmax(child.maxY)));
                    }
                    m_nodes[first + i / 4] = node;
                }
            }
        }

        /// <summary>
        /// Go through the leaves that may hold what the query is looking for, the most promising ones first.
        /// </summary>
        public readonly void Run<TQuery>(ref TQuery query) where TQuery : struct, IBoxQuery
        {

            if (m_levelCount == 0) { return; }

            // What is left to visit, best one last. Height is the number of levels underneath, 0 for a leaf.
            float* costs = stackalloc float[k_MaxPending];
            int* indices = stackalloc int[k_MaxPending];
            int* heights = stackalloc int[k_MaxPending];
            int count = 1;

            costs[0] = 0f;
            indices[0] = 0;
            heights[0] = m_levelCount;

            while (count > 0)
            {

                count--;
                int index = indices[count], height = heights[count];

                if (costs[count] >= query.limit) { continue; }

                if (height == 0)
                {
                    query.Visit(index);
                    continue;
                }

                float4 cost = query.Cost(m_nodes[m_levels[height - 1] + index]);
                float* laneCosts = (float*)&cost;
                int first = count;

                for (int hits = bitmask(cost < query.limit); hits != 0; hits &= hits - 1)
                {
                    int lane = tzcnt(hits), at = count++;
                    while (at > first && costs[at - 1] < laneCosts[lane])
                    {
                        costs[at] = costs[at - 1];
                        indices[at] = indices[at - 1];
                        at--;
                    }
                    costs[at] = laneCosts[lane];
                    indices[at] = index * 4 + lane;
                    heights[count - 1] = height - 1;
                }

            }

        }

    }

}
