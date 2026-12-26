using System;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

public static class TravelForecastVerification
{
    private static Assembly Runtime;
    private static Type ShipType, StatsType, MoveType;
    private static MethodInfo Estimate, MetricStep, WarpStep, AdvancePhase, TryStartCharge, Request;
    private static int Checks;
    private const float StepSeconds = 0.02f;

    public static void Run()
    {
        try
        {
            Runtime = typeof(_Project.Scripts.Ships.Ship).Assembly;
            ShipType = Runtime.GetType("_Project.Scripts.Ships.Ship", true);
            StatsType = Runtime.GetType("_Project.Scripts.Ships.ShipStats", true);
            MoveType = Runtime.GetType("_Project.Scripts.Simulation.Ships.MoveToPointParams", true);
            Estimate = Runtime.GetType("_Project.Scripts.Simulation.Ships.Movement.ShipTravelPlanner", true).GetMethod("Estimate");
            MetricStep = Runtime.GetType("_Project.Scripts.Simulation.Ships.Movement.ShipMetricMotion", true).GetMethod("Step");
            var processor = Runtime.GetType("_Project.Scripts.Simulation.Ships.Movement.ShipWarpProcessor", true);
            WarpStep = processor.GetMethod("Process");
            AdvancePhase = processor.GetMethod("AdvancePhase");
            TryStartCharge = processor.GetMethod("TryStartCharge");
            Request = processor.GetMethod("TryRequestWarp");

            // После двух ходов варпа остаётся точный подлёт на 0,2 единицы.
            var farShip = Ship(50, 0.15f);
            var farMove = Move(1);
            var far = Compare(farShip, farMove);
            Check(Preferred(far) == "Warp", "Far target chooses warp");
            Near(Turns(far, "Metric"), 10, 0.03, "Metric time matches distance");
            Near(Turns(far, "Warp"), 7, 0.03, "Three charge turns, two warp turns and two turns of final approach");
            // При точном приказе прогноз учитывает участок от выхода из варпа до цели.
            var exact = Move(10, 0.1f);
            Set(exact, "KeepSpeed", false);
            Check(Preferred(Compare(Ship(50, 50), exact)) == "Warp", "An exact trip uses warp and the final approach");
            var patrol = Compare(Ship(30, 250), Move(1000, 200));
            Check(Preferred(patrol) == "Warp" && (double)Field(Field(patrol, "Warp"), "ApproachSeconds") == 0,
                "Patrol reaches its point on warp exit");
            Near(Turns(patrol, "Warp"), 5, 0.0001, "No extra turn at warp exit");
            foreach (float distance in new[] { 201f, 200f, 30f })
            {
                var trip = Compare(Ship(50, 50), Move(distance + 0.5f));
                Near((double)Field(Field(trip, "Warp"), "WarpSeconds"), Math.Ceiling(distance / 100d) * 2, 0.0001,
                    "Cruise duration after charge for distance " + distance);
            }
            var near = Compare(Ship(50, 50), Move(0.55f));
            Check(Preferred(near) == "Metric", "Near target chooses metric");
            Check(Status(Compare(Ship(50, 50), Move(0.4f)), "Warp") == "Unavailable", "Charge cannot pass warp exit point");
            var arrived = Compare(Ship(50, 50), Move(1, 10));
            Near(Turns(arrived, "Metric"), 0, 0, "Arrival tolerance is respected");
            Check(Preferred(arrived) == "Metric", "Already arrived does not charge warp");

            var unaligned = Ship(50, 0.15f, 180, 0);
            var turning = Compare(unaligned, Move(2));
            Check((double)Field(Field(turning, "Warp"), "PreparationSeconds") >= 2, "Preparation waits for a turn boundary");
            Check(Preferred(Compare(Ship(50, 0.01f), Move(1))) == "Metric", "Independent slow warp speed changes choice");

            var approach = Compare(Ship(300, 1), Move(5));
            Near((double)Field(Field(approach, "Warp"), "ApproachSeconds"), 0.2 / 0.3, 0.03,
                "The ship covers only the remaining distance after warp");

            Near(Turns(far, "Warp") * 2, Replay(Ship(50, 0.15f), farMove, true), 0.05, "Forecast matches tick-by-tick warp execution");
            Near(Turns(turning, "Warp") * 2, Replay(Ship(50, 0.15f, 180, 0), Move(2), true), 0.05, "Preparation forecast matches execution");
            Near(Turns(approach, "Warp") * 2, Replay(Ship(300, 1), Move(5), true), 0.05, "Final approach forecast matches execution");
            Near(Turns(near, "Metric") * 2, Replay(Ship(50, 50), Move(0.55f), false), 0.03, "Metric forecast matches execution");

            var coarseShip = Ship(50, 50, 130, 0, 0.2f, 0.001f);
            var coarseMove = Move(1);
            var coarse = Estimate.Invoke(null, new[] { coarseShip, coarseMove, (object)2f });
            Near(Turns(coarse, "Metric") * 2, ReplayGlobalMetric(coarseShip, coarseMove), 0.0001, "Forecast matches metric motion at a coarse time step");
            var stoppingMove = Move(1, 0.002f);
            Set(stoppingMove, "KeepSpeed", false);
            var stopping = Compare(Ship(50, 0, 90, 0), stoppingMove);
            Near(Turns(stopping, "Metric") * 2, Replay(Ship(50, 0, 90, 0), stoppingMove, false), 0.03, "Stopping and course correction match execution");
            Check((double)Field(Field(Compare(Ship(50, 50, 4.9f), Move(2)), "Warp"), "PreparationSeconds") == 0, "Inside course tolerance charges immediately");
            Check((double)Field(Field(Compare(Ship(50, 50, 5.1f), Move(2)), "Warp"), "PreparationSeconds") >= 2, "Outside course tolerance waits for next turn");

            var stopped = Ship(50, 50, 0, 0, 0, 0);
            var immobile = Compare(stopped, Move(1));
            Check(Status(immobile, "Metric") == "Unavailable" && Status(immobile, "Warp") == "Unavailable", "No propulsion from rest is unavailable");
            Check(Status(Compare(Ship(50, 0), Move(1)), "Warp") == "Unavailable", "Zero warp speed is unavailable");
            Check(Status(Compare(Ship(0, 50, 0, 0), Move(1)), "Metric") == "Unavailable", "Zero metric speed is unavailable");

            // Возле внешней орбиты последний шаг прогноза может быть меньше шага сетки float.
            var outerShip = Ship(30, 0, -53.13f, agility: 1, acceleration: 2);
            var point = new Vector3(1300f, 1300f, 0f);
            var start = point - new Vector3(0.08f, 0.06f, 0f);
            var outerMove = Move(0, 0.1f);
            Set(outerMove, "KeepSpeed", false);
            Set(outerShip, "Position", start);
            Set(outerMove, "Destination", point);
            var outerForecast = Compare(outerShip, outerMove);
            Check(Status(outerForecast, "Metric") == "Completed" && Turns(outerForecast, "Metric") > 0,
                "Forecast reaches an exact target near the outer orbit without exhausting the step budget");
            Check(start.Equals(Field(outerShip, "Position")) && point.Equals(Field(outerMove, "Destination")),
                "Forecast preserves absolute ship and target coordinates");

            var limited = Compare(Ship(50, 50), Move(1000));
            Check(Status(limited, "Metric") == "LowerBound", "Long route uses a proven metric lower bound");
            Check(Preferred(limited) == "Warp", "Warp is faster than the best possible metric route");
            var unknown = Compare(Ship(50, 0), Move(1000000));
            Check(Status(unknown, "Metric") == "StepLimitReached" && Preferred(unknown) == "None", "Unresolved route still reports uncertainty");
            var invalidMove = Move(1);
            Set(invalidMove, "Destination", new Vector3(float.NaN, 0, 0));
            Check(Status(Compare(Ship(50, 50), invalidMove), "Metric") == "InvalidInput", "NaN input rejected");

            var committed = Ship(50, 50);
            Request.Invoke(null, new[] { committed, (object)Vector3.up });
            Check(Status(Compare(committed, Move(2)), "Metric") == "InvalidInput", "Committed warp is not replanned");
            var beforePosition = Field(farShip, "Position");
            var beforeRotation = Field(farShip, "Rotation");
            var beforeSpeed = Field(farShip, "CurrentSpeed");
            var beforeWarp = Field(farShip, "Warp");
            Compare(farShip, farMove);
            Check(beforePosition.Equals(Field(farShip, "Position")) && beforeRotation.Equals(Field(farShip, "Rotation"))
                && beforeSpeed.Equals(Field(farShip, "CurrentSpeed")) && beforeWarp.Equals(Field(farShip, "Warp")), "Forecast leaves source ship unchanged");

            Parallel.For(0, 8, i => {
                var result = Compare(farShip, farMove);
                if (Turns(result, "Warp") != Turns(far, "Warp") || Turns(result, "Metric") != Turns(far, "Metric"))
                    throw new Exception("Parallel forecasts differ");
            });
            Check(true, "Parallel forecasts are deterministic");
            Checks += ShipTravelAiVerification.Run();
            Debug.Log("TRAVEL_VERIFICATION_PASS checks=" + Checks);
            EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogError("TRAVEL_VERIFICATION_FAIL " + error);
            EditorApplication.Exit(1);
        }
    }

    private static object Ship(float metric, float warp, float heading = 0, float currentSpeed = -1, float agility = 3, float acceleration = 8)
    {
        var ship = FormatterServices.GetUninitializedObject(ShipType);
        var stats = Activator.CreateInstance(StatsType);
        Set(stats, "MetricSpeed", metric); Set(stats, "WarpSpeed", warp);
        Set(stats, "Agility", agility); Set(stats, "Acceleration", acceleration);
        Set(ship, "Stats", stats); Set(ship, "Position", Vector3.zero);
        Set(ship, "Rotation", Quaternion.Euler(0, 0, heading));
        Set(ship, "CurrentSpeed", currentSpeed < 0 ? metric * 0.001f : currentSpeed);
        return ship;
    }

    private static object Move(float distance, float tolerance = 0.0001f)
    {
        var move = Activator.CreateInstance(MoveType);
        Set(move, "Destination", Vector3.up * distance); Set(move, "Tolerance", tolerance); Set(move, "KeepSpeed", true);
        return move;
    }

    private static double Replay(object ship, object move, bool warp)
    {
        if (warp) Request.Invoke(null, new[] { ship, Field(move, "Destination") });
        bool started = false;
        double elapsed = 0;
        for (int tick = 0; tick < 10000; tick++)
        {
            if (!warp && Arrived(ship, move)) return elapsed;
            if (warp && tick % 100 == 0)
            {
                AdvancePhase.Invoke(null, new[] { ship });
                TryStartCharge.Invoke(null, new[] { ship });
            }
            bool handled = warp && (bool)WarpStep.Invoke(null, new[] { ship, (object)StepSeconds, 100 - tick % 100 });
            string phase = Field(Field(ship, "Warp"), "Phase").ToString();
            if (phase != "Metric") started = true;
            if (!handled)
            {
                if ((!warp || started) && Arrived(ship, move)) return elapsed;
                var parameters = Activator.CreateInstance(MoveType);
                Set(parameters, "Destination", Field(move, "Destination"));
                Set(parameters, "KeepSpeed", warp && !started || (bool)Field(move, "KeepSpeed"));
                Set(parameters, "Tolerance", warp && !started ? 0f : Field(move, "Tolerance"));
                MetricStep.Invoke(null, new[] { ship, parameters, (object)StepSeconds });
            }
            elapsed += StepSeconds;
            if ((!warp || started && phase == "Metric") && Arrived(ship, move)) return elapsed;
        }
        throw new Exception("Replay exceeded test horizon");
    }

    private static double ReplayGlobalMetric(object ship, object move)
    {
        // Крупный шаг остаётся отдельной проверкой математического прогноза.
        for (int turn = 0; turn < 10000; turn++)
        {
            if (Arrived(ship, move)) return turn * 2;
            MetricStep.Invoke(null, new[] { ship, move, (object)2f });
        }
        throw new Exception("Global replay exceeded test horizon");
    }

    private static bool Arrived(object ship, object move) => Vector3.Distance((Vector3)Field(ship, "Position"), (Vector3)Field(move, "Destination")) <= (float)Field(move, "Tolerance");
    private static object Compare(object ship, object move) => Estimate.Invoke(null, new[] { ship, move, (object)StepSeconds });
    private static object Field(object value, string name) => value.GetType().GetField(name).GetValue(value);
    private static void Set(object value, string name, object data) => value.GetType().GetField(name).SetValue(value, data);
    private static string Preferred(object result) => result.GetType().GetProperty("PreferredMode").GetValue(result).ToString();
    private static string Status(object result, string route) => Field(Field(result, route), "Status").ToString();
    private static double Turns(object result, string route) => (double)Field(result, route).GetType().GetProperty("TotalTurns").GetValue(Field(result, route));
    private static void Near(double actual, double expected, double tolerance, string message) => Check(!double.IsNaN(actual) && Math.Abs(actual - expected) <= tolerance, message + " actual=" + actual + " expected=" + expected);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Checks++;
        Debug.Log("TRAVEL_CHECK_PASS " + message);
    }
}
