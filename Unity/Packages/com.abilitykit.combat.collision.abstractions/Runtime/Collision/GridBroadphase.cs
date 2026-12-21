using System;
using System.Collections.Generic;

namespace AbilityKit.Combat.Collision
{
    /// <summary>
    /// 基于网格的广相实现。候选查询复用工作区，由调用方串行地更新和查询。
    /// </summary>
    public sealed class GridBroadphase : IBroadphase
    {
        private const int MaxCachedBuckets = 64;
        private const int MaxCachedBucketCapacity = 64;
        private readonly float _cellSize;
        private readonly Dictionary<int, CellEntry> _colliderToCell;
        private readonly Dictionary<long, List<int>> _cells;
        private readonly Stack<List<int>> _emptyBuckets = new Stack<List<int>>();
        private readonly HashSet<int> _seen = new HashSet<int>();

        /// <summary>
        /// 记录碰撞体覆盖的闭合网格坐标范围，以及该范围是否有效。
        /// </summary>
        private struct CellEntry
        {
            public int MinX;
            public int MinY;
            public int MinZ;
            public int MaxX;
            public int MaxY;
            public int MaxZ;

            public bool IsValid;

            public bool SameRange(int mnX, int mnY, int mnZ, int mxX, int mxY, int mxZ)
                => MinX == mnX && MinY == mnY && MinZ == mnZ && MaxX == mxX && MaxY == mxY && MaxZ == mxZ;
        }

        /// <summary>
        /// 创建网格；cellSize 为单元边长，poolSize 为索引字典的初始容量。
        /// </summary>
        public GridBroadphase(float cellSize = 4f, int poolSize = 1024)
        {
            _cellSize = cellSize;
            _colliderToCell = new Dictionary<int, CellEntry>(poolSize);
            _cells = new Dictionary<long, List<int>>(poolSize);
        }

        /// <summary>
        /// 移除全部碰撞体和缓存的空格桶。
        /// </summary>
        public void Clear()
        {
            _colliderToCell.Clear();
            _cells.Clear();
            _emptyBuckets.Clear();
            _seen.Clear();
        }

        /// <summary>
        /// 更新碰撞体的覆盖格；覆盖范围不变时保留原桶和候选顺序。
        /// </summary>
        public void Update(int colliderId, in Core.Mathematics.Aabb worldAabb)
        {
            var center = worldAabb.Center;
            var extents = worldAabb.Extents * 0.5f;

            var minCX = WorldToCell(center.X - extents.X);
            var minCY = WorldToCell(center.Y - extents.Y);
            var minCZ = WorldToCell(center.Z - extents.Z);
            var maxCX = WorldToCell(center.X + extents.X);
            var maxCY = WorldToCell(center.Y + extents.Y);
            var maxCZ = WorldToCell(center.Z + extents.Z);

            bool exists = _colliderToCell.TryGetValue(colliderId, out var oldEntry);

            if (exists && oldEntry.IsValid)
            {
                if (oldEntry.SameRange(minCX, minCY, minCZ, maxCX, maxCY, maxCZ))
                {
                    return;
                }

                RemoveFromRange(colliderId, in oldEntry);
            }

            for (var cx = minCX; cx <= maxCX; cx++)
            {
                for (var cy = minCY; cy <= maxCY; cy++)
                {
                    for (var cz = minCZ; cz <= maxCZ; cz++)
                    {
                        var key = GetCellKey(cx, cy, cz);
                        if (!_cells.TryGetValue(key, out var list))
                        {
                            list = _emptyBuckets.Count == 0 ? new List<int>(4) : _emptyBuckets.Pop();
                            _cells[key] = list;
                        }
                        list.Add(colliderId);
                    }
                }
            }

            _colliderToCell[colliderId] = new CellEntry
            {
                MinX = minCX,
                MinY = minCY,
                MinZ = minCZ,
                MaxX = maxCX,
                MaxY = maxCY,
                MaxZ = maxCZ,
                IsValid = true
            };
        }

        /// <summary>
        /// 从占用的所有网格移除碰撞体；句柄不存在时无操作。
        /// </summary>
        public void Remove(int colliderId)
        {
            if (!_colliderToCell.TryGetValue(colliderId, out var entry) || !entry.IsValid)
                return;

            RemoveFromRange(colliderId, in entry);
            _colliderToCell.Remove(colliderId);
        }

        private void RemoveFromRange(int colliderId, in CellEntry entry)
        {
            for (var cx = entry.MinX; cx <= entry.MaxX; cx++)
            {
                for (var cy = entry.MinY; cy <= entry.MaxY; cy++)
                {
                    for (var cz = entry.MinZ; cz <= entry.MaxZ; cz++)
                    {
                        var key = GetCellKey(cx, cy, cz);
                        if (_cells.TryGetValue(key, out var list))
                        {
                            list.Remove(colliderId);
                            if (list.Count == 0)
                            {
                                _cells.Remove(key);
                                if (list.Capacity <= MaxCachedBucketCapacity && _emptyBuckets.Count < MaxCachedBuckets)
                                    _emptyBuckets.Push(list);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 按格子遍历中首次遇到的顺序写入去重后的候选；查询容量受数组长度与 maxResults 共同限制。
        /// 不检查候选是否与查询包围盒精确重叠。
        /// </summary>
        public int Query(in Core.Mathematics.Aabb queryAabb, int[] results, int maxResults)
        {
            if (results == null || results.Length == 0 || maxResults <= 0)
                return 0;

            var center = queryAabb.Center;
            var extents = queryAabb.Extents * 0.5f;

            var minCX = WorldToCell(center.X - extents.X);
            var minCY = WorldToCell(center.Y - extents.Y);
            var minCZ = WorldToCell(center.Z - extents.Z);
            var maxCX = WorldToCell(center.X + extents.X);
            var maxCY = WorldToCell(center.Y + extents.Y);
            var maxCZ = WorldToCell(center.Z + extents.Z);

            var limit = Math.Min(results.Length, maxResults);
            var count = 0;

            for (var cx = minCX; cx <= maxCX; cx++)
            {
                for (var cy = minCY; cy <= maxCY; cy++)
                {
                    for (var cz = minCZ; cz <= maxCZ; cz++)
                    {
                        var key = GetCellKey(cx, cy, cz);
                        if (_cells.TryGetValue(key, out var list))
                        {
                            for (var index = 0; index < list.Count; index++)
                            {
                                var id = list[index];
                                if (count == 1)
                                {
                                    if (results[0] == id) continue;
                                    _seen.Clear();
                                    _seen.Add(results[0]);
                                    _seen.Add(id);
                                }
                                else if (count > 1 && !_seen.Add(id)) continue;
                                results[count++] = id;
                                if (count == limit) return count;
                            }
                        }
                    }
                }
            }

            return count;
        }

        private int WorldToCell(float worldCoord)
        {
            return (int)System.Math.Floor(worldCoord / _cellSize);
        }

        private static long GetCellKey(int cx, int cy, int cz)
        {
            return ((long)cx << 42) | ((long)cy << 21) | (long)cz;
        }
    }
}
