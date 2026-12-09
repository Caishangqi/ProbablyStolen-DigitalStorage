// Unity members the linked sources touch; the tests need no engine.
namespace UnityEngine
{
    internal readonly struct Vector2
    {
        internal static Vector2 zero => default;
    }

    internal static class Object
    {
        internal static void Destroy(object gameObject) { }
    }
}
