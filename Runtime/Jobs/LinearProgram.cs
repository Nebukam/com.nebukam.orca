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
using static Nebukam.ORCA.Geometry;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA
{

    /// <summary>
    /// Finds the best velocity satisfying a set of constraints. From the RVO2 library, http://gamma.cs.unc.edu/RVO2/
    /// </summary>
    internal static class LinearProgram
    {

        const float k_Epsilon = 0.00001f;

        /// <summary>
        /// The velocity closest to the preferred one that satisfies all the lines, without exceeding max speed.
        /// When there is none, lines set by obstacles still hold and the others are violated as little as possible.
        /// </summary>
        /// <param name="lines">Lines set by obstacles have to be first.</param>
        /// <param name="scratch">Any list, its content will be lost.</param>
        public static float2 Solve(in LineList lines, int obstacleLineCount, float maxSpeed, float2 prefVelocity, ref LineList scratch)
        {
            // Optimize closest point, inside or on the max speed circle.
            float2 result = lengthsq(prefVelocity) > maxSpeed * maxSpeed ? normalize(prefVelocity) * maxSpeed : prefVelocity;

            int failed = Program2(lines, maxSpeed, prefVelocity, false, ref result);
            if (failed < lines.length) { Program3(lines, obstacleLineCount, failed, maxSpeed, ref result, ref scratch); }
            return result;
        }

        /// <summary>
        /// Solves a one-dimensional linear program on a specified line, subject to the linear constraints
        /// defined by the lines before it and a circular constraint.
        /// </summary>
        /// <param name="target">The velocity to get close to, or the unit length direction to go towards.</param>
        /// <returns>False if it has no solution, in which case the result isn't modified.</returns>
        static bool Program1(in LineList lines, int lineIndex, float maxSpeed, float2 target, bool optimizeDirection, ref float2 result)
        {

            ORCALine line = lines[lineIndex];
            float2 point = line.point, dir = line.dir;

            float along = dot(point, dir);
            float discriminant = along * along + maxSpeed * maxSpeed - lengthsq(point);

            // Max speed circle fully invalidates the line.
            if (discriminant < 0f) { return false; }

            // The part of the line that is valid, to be reduced by each of the others.
            float4 left = -along - sqrt(discriminant);
            float4 right = -along + sqrt(discriminant);
            bool4 isInvalid = false;

            for (int i = 0; i < lineIndex; i += 4)
            {

                ORCALine4 others = lines.GetFour(i);
                float4 denominator = dir.x * others.dirY - dir.y * others.dirX;
                float4 numerator = others.dirX * (point.y - others.pointY) - others.dirY * (point.x - others.pointX);
                float4 t = numerator / denominator;

                bool4 isBefore = i + int4(0, 1, 2, 3) < lineIndex;
                bool4 isParallel = abs(denominator) <= k_Epsilon;
                bool4 isBound = isBefore & !isParallel;

                right = select(right, min(right, t), isBound & denominator >= 0f);
                left = select(left, max(left, t), isBound & denominator < 0f);
                isInvalid |= isBefore & isParallel & numerator < 0f;

            }

            float tLeft = cmax(left), tRight = cmin(right);
            if (any(isInvalid) || tLeft > tRight) { return false; }

            float best = optimizeDirection
                ? (dot(target, dir) > 0f ? tRight : tLeft)
                : clamp(dot(dir, target - point), tLeft, tRight);

            result = point + best * dir;
            return true;

        }

        /// <summary>
        /// Solves a two-dimensional linear program, starting from the best result there would be without lines.
        /// </summary>
        /// <returns>The index of the line it fails on, or the number of lines if successful.</returns>
        static int Program2(in LineList lines, float maxSpeed, float2 target, bool optimizeDirection, ref float2 result)
        {
            for (int i = 0; i < lines.length; i += 4)
            {

                ORCALine4 four = lines.GetFour(i);
                int left = (1 << min(4, lines.length - i)) - 1; // lines that haven't been checked yet, one bit each

                while (true)
                {
                    int violated = bitmask(four.Violation(result) > 0f) & left;
                    if (violated == 0) { break; }

                    // Result does not satisfy this one. Compute new optimal result, and see how it goes for the next ones.
                    int lane = tzcnt(violated);
                    if (!Program1(lines, i + lane, maxSpeed, target, optimizeDirection, ref result)) { return i + lane; }
                    left &= ~((2 << lane) - 1);
                }

            }
            return lines.length;
        }

        /// <summary>
        /// Solves a three-dimensional linear program: minimizes how far the result is on the wrong side of the worst line.
        /// </summary>
        /// <param name="firstLine">The line on which the 2D linear program failed.</param>
        static void Program3(
            in LineList lines, int obstacleLineCount, int firstLine, float maxSpeed, ref float2 result, ref LineList projected)
        {

            float distance = 0f;

            for (int i = firstLine; i < lines.length; i++)
            {

                ORCALine line = lines[i];
                float2 point = line.point, dir = line.dir;

                // Result isn't worse for this line than it is for the others.
                if (Det(dir, point - result) <= distance) { continue; }

                projected.Clear();
                for (int j = 0; j < obstacleLineCount; j += 4) { projected.AddFour(lines.GetFour(j), min(4, obstacleLineCount - j)); }

                // Where violating this line and another one would be equally bad.
                for (int j = obstacleLineCount; j < i; j += 4)
                {

                    ORCALine4 others = lines.GetFour(j);
                    float4 determinant = dir.x * others.dirY - dir.y * others.dirX;
                    float4 t = (others.dirX * (point.y - others.pointY) - others.dirY * (point.x - others.pointX)) / determinant;
                    bool4 isParallel = abs(determinant) <= k_Epsilon;

                    float4 x = others.dirX - dir.x, y = others.dirY - dir.y;
                    float4 invLength = rsqrt(x * x + y * y);

                    // A line without direction is never violated: use that for the ones going the same way, there is nothing to compare.
                    bool4 isSame = isParallel & dir.x * others.dirX + dir.y * others.dirY > 0f;

                    projected.AddFour(new ORCALine4
                    {
                        pointX = select(point.x + t * dir.x, 0.5f * (point.x + others.pointX), isParallel),
                        pointY = select(point.y + t * dir.y, 0.5f * (point.y + others.pointY), isParallel),
                        dirX = select(invLength * x, 0f, isSame),
                        dirY = select(invLength * y, 0f, isSame)
                    }, min(4, i - j));

                }

                // Optimize direction, at full speed.
                float2 direction = float2(-dir.y, dir.x), candidate = direction * maxSpeed;

                // This should in principle not fail: the result is by definition already in the feasible region of this
                // linear program. If it does, it is due to small floating point errors, and the current result is kept.
                if (Program2(projected, maxSpeed, direction, true, ref candidate) >= projected.length) { result = candidate; }

                distance = Det(dir, point - result);

            }

        }

    }

}
