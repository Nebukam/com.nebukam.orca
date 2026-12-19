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
    /// What agents have to do to avoid each other as well as obstacles.
    /// The maths are the ones of the RVO2 library, http://gamma.cs.unc.edu/RVO2/
    /// </summary>
    internal static class Constraints
    {

        const float k_Epsilon = 0.00001f;

        static float2 DirectionOr(float2 v, float2 fallback)
        {
            float lengthSq = lengthsq(v);
            return lengthSq > FLT_MIN_NORMAL ? v / sqrt(lengthSq) : fallback;
        }

        /// <summary>
        /// Line tangent to a disc, at the point in the given direction from its center.
        /// </summary>
        static ORCALine TangentToDisc(float2 center, float radius, float2 direction)
        {
            return new ORCALine { point = center + radius * direction, dir = float2(direction.y, -direction.x) };
        }

        /// <summary>
        /// What an agent has to do to avoid four others, given that they do the same.
        /// </summary>
        /// <param name="isFirst">
        /// Who goes which way if two agents are at the exact same spot. Has to be the opposite for the other one.
        /// </param>
        public static ORCALine4 AvoidAgents(
            in AgentBody self, in AgentBody a, in AgentBody b, in AgentBody c, in AgentBody d,
            float invTimeHorizon, float invTimeStep, bool4 isFirst)
        {

            float4x4 others = transpose(float4x4(
                float4(a.position, a.velocity), float4(b.position, b.velocity),
                float4(c.position, c.velocity), float4(d.position, d.velocity)));

            float4 relPosX = others.c0 - self.position.x, relPosY = others.c1 - self.position.y;
            float4 relVelX = self.velocity.x - others.c2, relVelY = self.velocity.y - others.c3;
            float4 distSq = relPosX * relPosX + relPosY * relPosY;
            float4 radius = self.radius + float4(a.radius, b.radius, c.radius, d.radius);
            float4 radiusSq = radius * radius;

            // Forbidden relative velocities are in a cone, cut by a disc on the side of the origin.
            // When already colliding, only the disc matters and the collision has to be over by the end of the step.
            bool4 isColliding = distSq <= radiusSq;
            float4 invTime = select(invTimeHorizon, invTimeStep, isColliding);

            // Vector from cutoff center to relative velocity.
            float4 wX = relVelX - invTime * relPosX, wY = relVelY - invTime * relPosY;
            float4 wLengthSq = wX * wX + wY * wY;
            float4 wDotPos = wX * relPosX + wY * relPosY;

            bool4 isOnDisc = isColliding | (wDotPos < 0f & wDotPos * wDotPos > radiusSq * wLengthSq);

            // Project on cut-off circle.
            float4 wLength = sqrt(wLengthSq);
            float4 unitWX = wX / wLength, unitWY = wY / wLength;

            bool4 isAtCenter = wLengthSq <= FLT_MIN_NORMAL;
            if (any(isAtCenter))
            {
                // There is no way out better than another: simply move apart.
                float4 distance = sqrt(distSq);
                bool4 isSameSpot = distSq <= FLT_MIN_NORMAL;
                unitWX = select(unitWX, select(-relPosX / distance, select(1f, -1f, isFirst), isSameSpot), isAtCenter);
                unitWY = select(unitWY, select(-relPosY / distance, 0f, isSameSpot), isAtCenter);
            }

            float4 outOfDisc = radius * invTime - wLength;

            // Project on legs, the left one or the right one.
            float4 leg = sqrt(distSq - radiusSq);
            bool4 isLeft = relPosX * wY - relPosY * wX > 0f;
            float4 legDirX = select(-(relPosX * leg + relPosY * radius), relPosX * leg - relPosY * radius, isLeft) / distSq;
            float4 legDirY = select(-(-relPosX * radius + relPosY * leg), relPosX * radius + relPosY * leg, isLeft) / distSq;
            float4 alongLeg = relVelX * legDirX + relVelY * legDirY;

            // Smallest change to the relative velocity that gets it out of there. Each agent does half of it.
            float4 changeX = select(alongLeg * legDirX - relVelX, outOfDisc * unitWX, isOnDisc);
            float4 changeY = select(alongLeg * legDirY - relVelY, outOfDisc * unitWY, isOnDisc);

            return new ORCALine4
            {
                pointX = self.velocity.x + 0.5f * changeX,
                pointY = self.velocity.y + 0.5f * changeY,
                dirX = select(legDirX, unitWY, isOnDisc),
                dirY = select(legDirY, -unitWX, isOnDisc)
            };

        }

        /// <summary>
        /// What an agent has to do to avoid a segment it is on the right of.
        /// </summary>
        /// <param name="lines">Constraints set by segments that are closer.</param>
        /// <returns>False if there is nothing to do.</returns>
        public static bool TryAvoidSegment(
            in ObstacleSegment segment, float2 position, float2 velocity, float agentRadius, float invTimeHorizon,
            in LineList lines, out ORCALine line)
        {

            line = default;

            float radius = agentRadius + segment.thickness;
            float radiusSq = radius * radius;
            float cutoffRadius = radius * invTimeHorizon;
            float2 a = segment.a - position, b = segment.b - position, dir = segment.dir;
            bool convexA = segment.convexA, convexB = segment.convexB;

            // Is it already taken care of by a previous line?
            float2 cutoffA = invTimeHorizon * a, cutoffB = invTimeHorizon * b;
            for (int i = 0; i < lines.length; i += 4)
            {
                // That is when it already forbids everything within a radius of the segment.
                ORCALine4 four = lines.GetFour(i);
                bool4 isCovered = four.Violation(cutoffA) - cutoffRadius >= -k_Epsilon & four.Violation(cutoffB) - cutoffRadius >= -k_Epsilon;
                if (any(isCovered & i + int4(0, 1, 2, 3) < lines.length)) { return false; }
            }

            // Closest point on the line: 0 at a, 1 at b.
            float2 ab = b - a;
            float s = dot(-a, ab) / lengthsq(ab);
            float distSqA = lengthsq(a), distSqB = lengthsq(b), distSqLine = lengthsq(a + s * ab);

            #region Collision

            if (s < 0f && distSqA <= radiusSq)
            {
                // Collision with left vertex. Ignore if non-convex.
                if (!convexA) { return false; }
                line.dir = normalizesafe(float2(-a.y, a.x));
                return true;
            }

            if (s > 1f && distSqB <= radiusSq)
            {
                // Collision with right vertex. Ignore if non-convex,
                // or if it will be taken care of by the next segment.
                if (!convexB || Det(b, segment.nextDir) < 0f) { return false; }
                line.dir = normalizesafe(float2(-b.y, b.x));
                return true;
            }

            if (s >= 0f && s <= 1f && distSqLine <= radiusSq)
            {
                // Collision with the segment.
                line.dir = -dir;
                return true;
            }

            #endregion

            #region Legs

            // Without collision, forbidden velocities are within a truncated cone, one leg going around each end.
            // Both come from the same vertex when the segment is viewed obliquely,
            // and they simply extend the segment when a vertex isn't convex.

            float2 leftLeg, rightLeg;
            float2 previousDir = segment.previousDir, nextDir = segment.nextDir;
            bool sameVertex = distSqLine <= radiusSq;

            if (sameVertex && s < 0f)
            {
                // The left vertex defines both legs.
                if (!convexA) { return false; }
                b = a;
                distSqB = distSqA;
                convexB = convexA;
                nextDir = dir;
            }
            else if (sameVertex)
            {
                // The right vertex defines both legs.
                if (!convexB) { return false; }
                a = b;
                distSqA = distSqB;
                convexA = convexB;
                previousDir = dir;
            }

            if (convexA)
            {
                float leg = sqrt(max(0f, distSqA - radiusSq));
                leftLeg = float2(a.x * leg - a.y * radius, a.x * radius + a.y * leg) / distSqA;
            }
            else { leftLeg = -dir; }

            if (convexB)
            {
                float leg = sqrt(max(0f, distSqB - radiusSq));
                rightLeg = float2(b.x * leg + b.y * radius, -b.x * radius + b.y * leg) / distSqB;
            }
            else { rightLeg = dir; }

            // Legs can never point into the neighboring segment when the vertex is convex, take its cutoff line instead.
            // If the velocity is projected on such a "foreign" leg, that segment is the one adding a constraint.

            bool isLeftForeign = convexA && Det(leftLeg, -previousDir) >= 0f;
            if (isLeftForeign) { leftLeg = -previousDir; }

            bool isRightForeign = convexB && Det(rightLeg, nextDir) <= 0f;
            if (isRightForeign) { rightLeg = nextDir; }

            #endregion

            #region Projection

            // Project the current velocity on whatever is the closest: one end of the cutoff line, the line itself, or a leg.

            float2 leftCutoff = invTimeHorizon * a, rightCutoff = invTimeHorizon * b, cutoff = rightCutoff - leftCutoff;
            float t = sameVertex ? 0.5f : dot(velocity - leftCutoff, cutoff) / lengthsq(cutoff);
            float tLeft = dot(velocity - leftCutoff, leftLeg);
            float tRight = dot(velocity - rightCutoff, rightLeg);
            float2 away = sameVertex ? DirectionOr(-a, float2(1f, 0f)) : float2(dir.y, -dir.x);

            if (tLeft < 0f && (t < 0f || (sameVertex && tRight < 0f)))
            {
                line = TangentToDisc(leftCutoff, cutoffRadius, DirectionOr(velocity - leftCutoff, away));
                return true;
            }

            if (tRight < 0f && t > 1f)
            {
                line = TangentToDisc(rightCutoff, cutoffRadius, DirectionOr(velocity - rightCutoff, away));
                return true;
            }

            float distSqCutoff = t < 0f || t > 1f || sameVertex ? float.MaxValue : distancesq(velocity, leftCutoff + t * cutoff);
            float distSqLeft = tLeft < 0f ? float.MaxValue : distancesq(velocity, leftCutoff + tLeft * leftLeg);
            float distSqRight = tRight < 0f ? float.MaxValue : distancesq(velocity, rightCutoff + tRight * rightLeg);

            float2 origin;
            if (distSqCutoff <= distSqLeft && distSqCutoff <= distSqRight)
            {
                origin = leftCutoff;
                line.dir = -dir;
            }
            else if (distSqLeft <= distSqRight)
            {
                if (isLeftForeign) { return false; }
                origin = leftCutoff;
                line.dir = leftLeg;
            }
            else
            {
                if (isRightForeign) { return false; }
                origin = rightCutoff;
                line.dir = -rightLeg;
            }

            line.point = origin + cutoffRadius * float2(-line.dir.y, line.dir.x);
            return true;

            #endregion

        }

    }

}
