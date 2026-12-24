using System.Collections.Generic;
using UnityEngine;

namespace NoMapOverhaul.Hud;

/// <summary>
/// Lines on the game's 3D HUD as one mesh, drawn by a copy of one of the HUD's own line quads. The copy keeps the quad's
/// material and style component, so it follows the player's HUD theme. Points and thickness are in the units of the
/// quad's parent.
/// </summary>
internal sealed class PhysicalLineBatch
{
    private readonly GameObject _object;
    private readonly Mesh _mesh = new() { hideFlags = HideFlags.HideAndDontSave };
    private readonly List<Vector3> _vertices = new();
    private readonly List<Vector2> _uvs = new();
    private readonly List<int> _indices = new();

    public PhysicalLineBatch(string name, MeshRenderer line)
    {
        _mesh.MarkDynamic();
        var copy = Object.Instantiate(line, line.transform.parent);
        copy.enabled = true;
        copy.transform.localPosition = Vector3.zero;
        copy.transform.localRotation = Quaternion.identity;
        copy.transform.localScale = Vector3.one;
        copy.GetComponent<MeshFilter>().sharedMesh = _mesh;
        _object = copy.gameObject;
        _object.name = name;
    }

    /// <summary>False once the HUD this was made on is gone.</summary>
    public bool Alive => _object != null;

    public void SetActive(bool active)
    {
        if (_object != null && _object.activeSelf != active) _object.SetActive(active);
    }

    public void Clear()
    {
        _vertices.Clear();
        _uvs.Clear();
        _indices.Clear();
    }

    public void Add(Vector2 from, Vector2 to, float thickness)
    {
        var along = (to - from).normalized * (thickness * 0.5f);
        var side = new Vector2(-along.y, along.x);
        var first = _vertices.Count;
        _vertices.Add(from - side);
        _vertices.Add(to - side);
        _vertices.Add(from + side);
        _vertices.Add(to + side);
        _uvs.Add(Vector2.zero);
        _uvs.Add(Vector2.right);
        _uvs.Add(Vector2.up);
        _uvs.Add(Vector2.one);
        _indices.Add(first);
        _indices.Add(first + 3);
        _indices.Add(first + 1);
        _indices.Add(first + 3);
        _indices.Add(first);
        _indices.Add(first + 2);
    }

    public void Apply()
    {
        _mesh.Clear();
        _mesh.SetVertices(_vertices);
        _mesh.SetUVs(0, _uvs);
        _mesh.SetTriangles(_indices, 0);
    }

    public void Destroy()
    {
        if (_object != null) Object.Destroy(_object);
        Object.Destroy(_mesh);
    }
}
