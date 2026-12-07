using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Level.Runtime.Math
{
    /// <summary>
    /// Чистая математика сетки дорожного сегмента — без валидации.
    /// Принимает ConnectionPoint напрямую, возвращает клетки и выходы.
    /// Валидация входных данных — задача вызывающего кода (LevelSegmentValidator).
    /// </summary>
    public static class GridMath
    {
        /// <summary>
        /// Выход сегмента в координатах сетки (чистые данные).
        /// </summary>
        public readonly struct SegmentExit
        {
            public readonly int exitIndex;
            public readonly Vector2Int nextCell;
            public readonly int turn;

            public SegmentExit(int exitIndex, Vector2Int nextCell, int turn)
            {
                this.exitIndex = exitIndex;
                this.nextCell = nextCell;
                this.turn = turn;
            }
        }

        /// <summary>
        /// Результат расчёта сетки сегмента: клетки и выходы.
        /// </summary>
        public readonly struct SegmentGridLayout
        {
            public readonly Vector2Int[] Cells;
            public readonly SegmentExit[] Exits;

            public SegmentGridLayout(Vector2Int[] cells, SegmentExit[] exits)
            {
                Cells = cells;
                Exits = exits;
            }

            public bool IsValid => Cells != null && Cells.Length > 0 && Exits != null && Exits.Length > 0;
        }

        /// <summary>
        /// Считает клетки сегмента и выходы в координатах сетки.
        /// </summary>
        /// <param name="entry">Точка входа (ConnectionPoint)</param>
        /// <param name="exits">Точки выхода (ConnectionPoint[])</param>
        /// <param name="cellSize">Размер клетки</param>
        /// <param name="errors">Выход: список ошибок геометрии (не валидация null/backward)</param>
        /// <returns>Клетки и выходы сегмента</returns>
        public static SegmentGridLayout Compute(
            ConnectionPoint entry,
            ConnectionPoint[] exits,
            float cellSize,
            out List<string> errors)
        {
            errors = new List<string>();

            if (cellSize <= 0f)
                errors.Add($"cellSize must be > 0, got {cellSize}");

            var empty = new SegmentGridLayout(Array.Empty<Vector2Int>(), Array.Empty<SegmentExit>());

            if (errors.Count > 0)
                return empty;

            // Grid frame
            Vector3 fwd = Flat(entry.transform.forward);
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 origin = entry.transform.position + fwd * (cellSize * 0.5f);

            var bakedExits = new List<SegmentExit>();
            var usedTurns = new HashSet<int>();
            Vector2Int min = Vector2Int.zero, max = Vector2Int.zero;

            for (int i = 0; i < exits.Length; i++)
            {
                var e = exits[i];

                Vector3 dir = Flat(e.transform.forward);
                float angle = Vector3.SignedAngle(fwd, dir, Vector3.up);
                int turn = (Mathf.RoundToInt(angle / 90f) % 4 + 4) % 4;

                Vector3 half = dir * (cellSize * 0.5f);
                Vector2Int inner = ToCell(e.transform.position - half, origin, fwd, right, cellSize);
                Vector2Int next = ToCell(e.transform.position + half, origin, fwd, right, cellSize);

                bakedExits.Add(new SegmentExit(i, next, turn));

                min = Vector2Int.Min(min, inner);
                max = Vector2Int.Max(max, inner);
            }

            if (bakedExits.Count == 0)
                return empty;

            // Build cells grid
            var cellsList = new List<Vector2Int>();
            for (int x = min.x; x <= max.x; x++)
                for (int y = min.y; y <= max.y; y++)
                    cellsList.Add(new Vector2Int(x, y));

            return new SegmentGridLayout(cellsList.ToArray(), bakedExits.ToArray());
        }

        public static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.normalized;
        }

        public static Vector2Int ToCell(Vector3 p, Vector3 origin, Vector3 fwd, Vector3 right, float cellSize)
        {
            Vector3 d = p - origin;
            return new Vector2Int(
                Mathf.RoundToInt(Vector3.Dot(d, right) / cellSize),
                Mathf.RoundToInt(Vector3.Dot(d, fwd) / cellSize));
        }

        public static Vector3 CellCenter(Vector2Int c, Vector3 origin, Vector3 fwd, Vector3 right, float cellSize) =>
            origin + right * (c.x * cellSize) + fwd * (c.y * cellSize);
    }
}