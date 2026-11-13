using System;

namespace ABS
{
    [Serializable]
    public class DirectoryProperty : PropertyBase
    {
        public string exportPath = "";

        // When true, bakes write to a fixed, timestamp-free folder per model
        // (".../[Model]/") and overwrite in place. Because the same PNG path is
        // reused and its .meta is never deleted, Unity preserves each texture's
        // GUID and every slice's fileID across rebakes, so prefab/material/
        // animation references survive re-baking (version-control / CI friendly).
        // Output is deterministic: view order = checkedSubViews index order,
        // frame order = framesForView index order, and slice names are the
        // fixed-width (4-digit) zero-padded frame index, count-independent so
        // names stay stable as the frame count changes. Known limitation:
        // inserting/removing a frame mid-sequence shifts the positional indices
        // after it, which re-targets those slices.
        public bool deterministicOutput = false;
    }
}
