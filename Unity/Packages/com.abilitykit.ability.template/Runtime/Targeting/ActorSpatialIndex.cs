#nullable enable
using System;
using System.Collections.Generic;
using Svelto.DataStructures;

namespace AbilityKit.Ability.Template
{
    internal sealed class ActorSpatialIndex
    {
        private const int MinimumActors = 32;
        private const int MaxQueryCells = 64;
        private const double CellSize = 4;
        private const double IndexedRadius = CellSize / 2;
        private const double CoordinateLimit = 4194304;
        private const double Padding = 0.000001;

        private readonly Dictionary<(int X, int Y), Bucket> _cells = new Dictionary<(int, int), Bucket>();
        private readonly List<int> _overflow = new List<int>();
        private readonly List<int> _candidates = new List<int>();
        private int[] _next = Array.Empty<int>();
        private int _indexedCount = -1;

        internal bool HasSnapshot => _indexedCount >= 0;

        internal void Invalidate() => _indexedCount = -1;

        internal void InvalidateForMove(in ActorComponent actor, BattlePoint destination)
        {
            if (!HasSnapshot || actor.Radius > IndexedRadius) return;

            var wasIndexed = TryGetCell(actor.X, actor.Y, out var previousCell);
            var staysIndexed = TryGetCell(destination.X, destination.Y, out var nextCell);
            if (wasIndexed != staysIndexed || (wasIndexed && previousCell != nextCell)) Invalidate();
        }

        internal ActorCandidates QuerySegment(in NB<ActorComponent> actors, int count, in ProjectileComponent projectile)
        {
            var endX = projectile.X + projectile.DirectionX * projectile.TravelPerTick;
            var endY = projectile.Y + projectile.DirectionY * projectile.TravelPerTick;
            var margin = IndexedRadius + Padding;
            return Query(in actors, count, Math.Min(projectile.X, endX) - margin, Math.Min(projectile.Y, endY) - margin,
                Math.Max(projectile.X, endX) + margin, Math.Max(projectile.Y, endY) + margin);
        }

        internal ActorCandidates QueryCircle(in NB<ActorComponent> actors, int count, double centerX, double centerY, double radius)
        {
            var margin = radius + Padding;
            return Query(in actors, count, centerX - margin, centerY - margin, centerX + margin, centerY + margin);
        }

        private ActorCandidates Query(in NB<ActorComponent> actors, int count, double minX, double minY, double maxX, double maxY)
        {
            if (count < MinimumActors || !WithinGrid(minX, minY) || !WithinGrid(maxX, maxY))
                return new ActorCandidates(count);

            var firstX = Cell(minX);
            var lastX = Cell(maxX);
            var firstY = Cell(minY);
            var lastY = Cell(maxY);
            if ((long)(lastX - firstX + 1) * (lastY - firstY + 1) > MaxQueryCells)
                return new ActorCandidates(count);

            if (_indexedCount != count) Rebuild(in actors, count);
            var denseThreshold = count / 2;
            if (_overflow.Count >= denseThreshold) return new ActorCandidates(count);

            _candidates.Clear();
            _candidates.AddRange(_overflow);
            for (var cellY = firstY; cellY <= lastY; cellY++)
            for (var cellX = firstX; cellX <= lastX; cellX++)
            {
                if (!_cells.TryGetValue((cellX, cellY), out var bucket)) continue;
                if (bucket.Count >= denseThreshold - _candidates.Count) return new ActorCandidates(count);
                for (var index = bucket.Head; index >= 0; index = _next[index])
                    _candidates.Add(index);
            }

            return new ActorCandidates(_candidates.Count, _candidates);
        }

        private void Rebuild(in NB<ActorComponent> actors, int count)
        {
            _cells.Clear();
            _overflow.Clear();
            if (_next.Length < count) Array.Resize(ref _next, Math.Max(count, _next.Length * 2));
            for (var index = 0; index < count; index++)
            {
                ref var actor = ref actors[index];
                if (actor.Radius > IndexedRadius || !TryGetCell(actor.X, actor.Y, out var cell))
                {
                    _overflow.Add(index);
                    continue;
                }

                _cells.TryGetValue(cell, out var bucket);
                _next[index] = bucket.Count == 0 ? -1 : bucket.Head;
                _cells[cell] = new Bucket(index, bucket.Count + 1);
            }

            _indexedCount = count;
        }

        private static bool WithinGrid(double x, double y) =>
            x >= -CoordinateLimit && x <= CoordinateLimit && y >= -CoordinateLimit && y <= CoordinateLimit;

        private static bool TryGetCell(double x, double y, out (int X, int Y) cell)
        {
            if (WithinGrid(x, y))
            {
                cell = (Cell(x), Cell(y));
                return true;
            }

            cell = default;
            return false;
        }

        private static int Cell(double coordinate) => (int)Math.Floor(coordinate / CellSize);

        private readonly struct Bucket
        {
            internal readonly int Head, Count;

            internal Bucket(int head, int count) => (Head, Count) = (head, count);
        }
    }

    internal readonly struct ActorCandidates
    {
        private readonly List<int>? _subset;

        internal ActorCandidates(int count, List<int>? subset = null) => (Count, _subset) = (count, subset);

        internal int Count { get; }

        internal int this[int index] => _subset == null ? index : _subset[index];
    }
}
