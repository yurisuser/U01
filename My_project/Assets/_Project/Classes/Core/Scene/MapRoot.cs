using UnityEngine;
using UnityEngine.SceneManagement;

namespace _Project.Scripts.Core.Scene
{
    // В редакторе у каждой отдельно открытой карты включена собственная камера.
    // EventSystem в проекте запускается с порядком −1000. Скрываем фон до его регистрации.
    [DisallowMultipleComponent, DefaultExecutionOrder(-10000)]
    public sealed class MapRoot : MonoBehaviour
    {
        private void Awake()
        {
            // До подписок и запуска слоёв скрываем подгружаемую карту. Дальше ей управляет SceneController.
            if (gameObject.scene != SceneManager.GetActiveScene())
                gameObject.SetActive(false);
        }
    }
}
