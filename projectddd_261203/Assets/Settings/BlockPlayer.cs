using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ZZZZ.Gameplay
{
    // An original block-built character; no external models or skins are required.
    public sealed class BlockPlayer : MonoBehaviour
    {
        [SerializeField] private Shader characterShader;
        [SerializeField, Min(0.1f)] private float walkSpeed = 3f;
        [SerializeField, Min(0.1f)] private float runSpeed = 5f;
        [SerializeField, Min(0.1f)] private float jumpHeight = 1.5f;
        [SerializeField] private Vector3 cameraOffset = new Vector3(-8f, 10f, 8f);

        private readonly List<Material> materials = new List<Material>();
        private CharacterController controller;
        private Transform model, leftArm, rightArm, leftLeg, rightLeg;
        private Camera followCamera;
        private Vector3 spawnPoint, cameraVelocity;
        private Quaternion fixedCameraRotation;
        private float verticalSpeed, stride, groundGrace, jumpBuffer;
        private float respawnBelow = -30f;
        private bool cameraInitialized;

        private void Awake()
        {
            // Ignore Raycast keeps spawn probes and camera collision from hitting the player.
            gameObject.layer = 2;
            controller = GetComponent<CharacterController>();
            if (controller == null)
                controller = gameObject.AddComponent<CharacterController>();
            controller.height = 1.86f;
            controller.radius = 0.29f;
            controller.center = Vector3.up * 0.93f;
            controller.stepOffset = 0.35f;
            controller.slopeLimit = 48f;
            controller.skinWidth = 0.025f;
            controller.minMoveDistance = 0f;
            spawnPoint = transform.position;
            BuildModel();
        }

        public void Initialize(Camera sceneCamera, Vector3 spawn, float fallLimit)
        {
            followCamera = sceneCamera;
            spawnPoint = spawn;
            respawnBelow = fallLimit;
            if (followCamera != null)
            {
                // Keep the scene's viewing angle and orthographic size throughout play.
                fixedCameraRotation = followCamera.transform.rotation;
                followCamera.orthographic = true;
                followCamera.nearClipPlane = 0.1f;
                followCamera.allowMSAA = false;
            }
            UpdateCamera(true);
        }

        private void Start()
        {
            if (followCamera == null)
                Initialize(Camera.main, spawnPoint, respawnBelow);
        }

        private void Update()
        {
            var keyboard = Keyboard.current;
            var gamepad = Gamepad.current;
            Vector2 input = Vector2.zero;
            bool running = false;
            bool jump = false;
            if (Application.isFocused)
            {
                if (keyboard != null)
                {
                    input.x = (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1f : 0f)
                        - (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1f : 0f);
                    input.y = (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1f : 0f)
                        - (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1f : 0f);
                    running = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
                    jump = keyboard.spaceKey.wasPressedThisFrame;
                    if (keyboard.rKey.wasPressedThisFrame)
                    {
                        Respawn();
                        return;
                    }
                }
                if (gamepad != null)
                {
                    Vector2 stick = gamepad.leftStick.ReadValue();
                    if (stick.sqrMagnitude > input.sqrMagnitude)
                        input = stick;
                    running |= gamepad.leftStickButton.isPressed;
                    jump |= gamepad.buttonSouth.wasPressedThisFrame;
                }
            }

            input = Vector2.ClampMagnitude(input, 1f);
            float dt = Time.deltaTime;
            Vector3 forward = followCamera != null ? followCamera.transform.forward : Vector3.forward;
            forward.y = 0f;
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            Vector3 direction = forward * input.y + right * input.x;

            groundGrace = controller.isGrounded ? 0.12f : groundGrace - dt;
            jumpBuffer = jump ? 0.15f : jumpBuffer - dt;
            if (controller.isGrounded && verticalSpeed < 0f)
                verticalSpeed = -2f;
            if (jumpBuffer > 0f && groundGrace > 0f)
            {
                verticalSpeed = Mathf.Sqrt(2f * 25f * jumpHeight);
                groundGrace = 0f;
                jumpBuffer = 0f;
            }
            verticalSpeed -= 25f * dt;
            Vector3 before = transform.position;
            CollisionFlags flags = controller.Move((direction * (running ? runSpeed : walkSpeed)
                + Vector3.up * verticalSpeed) * dt);
            if ((flags & CollisionFlags.Above) != 0 && verticalSpeed > 0f)
                verticalSpeed = 0f;

            if (direction.sqrMagnitude > 0.001f)
                model.rotation = Quaternion.RotateTowards(model.rotation,
                    Quaternion.LookRotation(direction), 720f * dt);
            Vector3 displacement = transform.position - before;
            displacement.y = 0f;
            Animate(displacement.magnitude, dt);
            if (transform.position.y < respawnBelow)
                Respawn();
        }

        private void LateUpdate()
        {
            UpdateCamera(false);
        }

        private void UpdateCamera(bool snap)
        {
            if (followCamera == null)
                return;
            Vector3 focus = transform.position + Vector3.up;
            Vector3 desired = focus + cameraOffset;
            // Occluders are handled by the outline, not by moving or orbiting the camera.
            bool instant = snap || !cameraInitialized;
            Vector3 position = instant ? desired : Vector3.SmoothDamp(
                followCamera.transform.position, desired, ref cameraVelocity, 0.12f);
            followCamera.transform.SetPositionAndRotation(position, fixedCameraRotation);
            cameraInitialized = true;
        }

        private void Respawn()
        {
            controller.enabled = false;
            transform.position = spawnPoint;
            controller.enabled = true;
            verticalSpeed = 0f;
            groundGrace = jumpBuffer = 0f;
            cameraVelocity = Vector3.zero;
            UpdateCamera(true);
        }

        private void Animate(float distance, float dt)
        {
            stride += distance * 9f;
            float swing = controller.isGrounded && distance > 0.001f ? Mathf.Sin(stride) * 35f : 0f;
            float blend = 1f - Mathf.Exp(-16f * dt);
            leftArm.localRotation = Quaternion.Slerp(leftArm.localRotation, Quaternion.Euler(swing, 0, 0), blend);
            rightArm.localRotation = Quaternion.Slerp(rightArm.localRotation, Quaternion.Euler(-swing, 0, 0), blend);
            leftLeg.localRotation = Quaternion.Slerp(leftLeg.localRotation, Quaternion.Euler(-swing, 0, 0), blend);
            rightLeg.localRotation = Quaternion.Slerp(rightLeg.localRotation, Quaternion.Euler(swing, 0, 0), blend);
        }

        private void BuildModel()
        {
            Shader shader = characterShader != null ? characterShader : Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                Debug.LogError("Block Player needs the URP Lit shader.", this);
                enabled = false;
                return;
            }
            Material skin = MakeMaterial(shader, "Skin", new Color(0.69f, 0.44f, 0.29f));
            Material shirt = MakeMaterial(shader, "Teal Shirt", new Color(0.03f, 0.65f, 0.65f));
            Material pants = MakeMaterial(shader, "Indigo Trousers", new Color(0.19f, 0.22f, 0.58f));
            Material hair = MakeMaterial(shader, "Brown Hair", new Color(0.15f, 0.08f, 0.045f));
            Material boots = MakeMaterial(shader, "Boots", new Color(0.16f, 0.17f, 0.21f));
            Material white = MakeMaterial(shader, "Eye Whites", new Color(0.9f, 0.92f, 0.93f));
            Material eyes = MakeMaterial(shader, "Blue Eyes", new Color(0.16f, 0.24f, 0.55f));
            model = Pivot("Block Model", transform, Vector3.zero);
            Cube("Torso", model, new Vector3(0, 1.08f, 0), new Vector3(0.5f, 0.66f, 0.28f), shirt);
            Cube("Head", model, new Vector3(0, 1.6f, 0), Vector3.one * 0.5f, skin);
            Cube("Hair Top", model, new Vector3(0, 1.8f, 0), new Vector3(0.52f, 0.12f, 0.52f), hair);
            Cube("Hair Back", model, new Vector3(0, 1.62f, -0.235f), new Vector3(0.52f, 0.36f, 0.06f), hair);
            for (int side = -1; side <= 1; side += 2)
            {
                Cube("Eye White", model, new Vector3(side * 0.13f, 1.62f, 0.255f), new Vector3(0.12f, 0.065f, 0.02f), white);
                Cube("Pupil", model, new Vector3(side * 0.11f, 1.62f, 0.27f), new Vector3(0.045f, 0.065f, 0.015f), eyes);
                Cube("Brow", model, new Vector3(side * 0.13f, 1.71f, 0.255f), new Vector3(0.13f, 0.04f, 0.025f), hair);
            }
            Cube("Nose", model, new Vector3(0, 1.54f, 0.27f), new Vector3(0.09f, 0.075f, 0.07f), skin);
            Cube("Mouth", model, new Vector3(0, 1.44f, 0.255f), new Vector3(0.18f, 0.045f, 0.02f), hair);
            leftArm = Arm("Left Arm", -0.37f, skin, shirt);
            rightArm = Arm("Right Arm", 0.37f, skin, shirt);
            leftLeg = Leg("Left Leg", -0.135f, pants, boots);
            rightLeg = Leg("Right Leg", 0.135f, pants, boots);
        }

        private Transform Arm(string label, float x, Material skin, Material shirt)
        {
            Transform pivot = Pivot(label, model, new Vector3(x, 1.4f, 0));
            Cube("Sleeve", pivot, new Vector3(0, -0.13f, 0), new Vector3(0.22f, 0.26f, 0.26f), shirt);
            Cube("Hand", pivot, new Vector3(0, -0.45f, 0), new Vector3(0.22f, 0.38f, 0.26f), skin);
            return pivot;
        }

        private Transform Leg(string label, float x, Material pants, Material boots)
        {
            Transform pivot = Pivot(label, model, new Vector3(x, 0.75f, 0));
            Cube("Trouser Leg", pivot, new Vector3(0, -0.3f, 0), new Vector3(0.25f, 0.6f, 0.28f), pants);
            Cube("Boot", pivot, new Vector3(0, -0.675f, 0.015f), new Vector3(0.25f, 0.15f, 0.31f), boots);
            return pivot;
        }

        private Material MakeMaterial(Shader shader, string label, Color color)
        {
            var result = new Material(shader) { name = "Block Player " + label };
            result.SetColor("_BaseColor", color);
            result.SetFloat("_Smoothness", 0f);
            materials.Add(result);
            return result;
        }

        private static Transform Pivot(string label, Transform parent, Vector3 position)
        {
            var result = new GameObject(label);
            result.layer = 2;
            result.transform.SetParent(parent, false);
            result.transform.localPosition = position;
            return result.transform;
        }

        private static void Cube(string label, Transform parent, Vector3 position, Vector3 size, Material material)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = label;
            cube.layer = 2;
            cube.transform.SetParent(parent, false);
            cube.transform.localPosition = position;
            cube.transform.localScale = size;
            Collider collider = cube.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            cube.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private void OnDestroy()
        {
            foreach (Material material in materials)
                if (material != null)
                    Destroy(material);
        }
    }
}
