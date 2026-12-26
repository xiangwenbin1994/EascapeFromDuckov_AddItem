using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DuckovItemAdder
{
    public class ModBehaviour : Duckov.Modding.ModBehaviour
    {
        private ItemAdderWindow _window;
        private bool _shutdown = true;
        private float _nextCatalogAttempt;

        protected override void OnAfterSetup()
        {
            base.OnAfterSetup();
            _shutdown = false;

            try
            {
                _window = new ItemAdderWindow();
                _window.TryPrepareCatalog();
                Debug.Log("[DuckovItemAdder] Ready. Press F3 while a save is loaded.");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        protected override void OnBeforeDeactivate()
        {
            Shutdown();
            base.OnBeforeDeactivate();
        }

        private void Update()
        {
            if (_shutdown || _window == null)
            {
                return;
            }

            if (!_window.CatalogPrepared && Time.unscaledTime >= _nextCatalogAttempt)
            {
                _nextCatalogAttempt = Time.unscaledTime + 1f;
                _window.TryPrepareCatalog();
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.f3Key.wasPressedThisFrame)
            {
                return;
            }

            if (!_window.IsOpen && CharacterMainControl.Main == null)
            {
                return;
            }

            try
            {
                _window.Toggle();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        private void OnDestroy()
        {
            Shutdown();
        }

        private void Shutdown()
        {
            if (_shutdown)
            {
                return;
            }

            _shutdown = true;
            try
            {
                if (_window != null)
                {
                    _window.Dispose();
                    _window = null;
                }
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }

            Debug.Log("[DuckovItemAdder] Deactivated.");
        }
    }
}
