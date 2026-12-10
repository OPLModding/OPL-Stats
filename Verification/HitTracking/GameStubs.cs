// Managed test doubles let the real SystemFunc implementation run without Unity.
namespace UnityEngine
{
    public class Component
    {
        public T GetComponent<T>() where T : Component => null;
        public T GetComponentInParent<T>() where T : Component => null;
    }
    public class GameObject
    {
        public T GetComponent<T>() where T : Component => null;
        public T GetComponentInParent<T>() where T : Component => null;
    }
    public class Rigidbody : Component { }
    public class Collider : Component { public Rigidbody attachedRigidbody; }
    public class Collision
    {
        public GameObject gameObject;
        public Collider collider;
        public Rigidbody rigidbody;
    }
}

public class Player : UnityEngine.Component { }
public class Stick : UnityEngine.Component { public Player Player { get; set; } }
public class PlayerBody : UnityEngine.Component
{
    public Player Player { get; set; }
    // Match the B1572 API: HasFallen is a property, HasSlipped is a field.
    public bool HasFallen { get; set; }
    public bool HasSlipped;
}
