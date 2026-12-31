#if UNITY_EDITOR
using System.Runtime.CompilerServices;

// Проверки редактора задают начальные условия NPC через те же операции Думателя.
[assembly: InternalsVisibleTo("Assembly-CSharp-Editor")]
#endif
