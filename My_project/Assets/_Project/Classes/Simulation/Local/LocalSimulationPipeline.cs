using System.Collections.Generic;
using _Project.Scripts.Simulation.Core;

namespace _Project.Scripts.Simulation.Local
{
    /// <summary>Конвейер локальных стадий для активной системы.</summary>
    public sealed class LocalSimulationPipeline : ISimulationPipeline
    {
        private readonly List<ILocalSimulationStage> _stages = new();

        public LocalSimulationPipeline()
        {
            _stages.Add(new Stages.Input.LocalInputStage());
            _stages.Add(new Stages.Perception.LocalPerceptionStage());
            _stages.Add(new Stages.Ai.LocalSpawnStage());
            _stages.Add(new Stages.Ai.LocalAiStage());
            _stages.Add(new Stages.Movement.LocalMovementStage());
            _stages.Add(new Stages.Interaction.LocalInteractionStage());
            _stages.Add(new Stages.Combat.LocalCombatStage());
            _stages.Add(new Stages.Events.LocalEventsStage());
            _stages.Add(new Stages.Snapshot.LocalSnapshotStage());
        }

        public string Name => "Local";

        public void RunStep(in SimulationStepContext context)
        {
            var gameState = context.GameState;
            var localCtx = new LocalSimulationContext(
                gameState,
                gameState?.GetActiveLocalSystem(),
                context.Day,
                context.DeltaTime,
                context.IsTurnStart);

            for (int i = 0; i < _stages.Count; i++)
                _stages[i].Run(in localCtx);
        }
    }
}
