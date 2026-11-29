using FleetBackend.Models;
using FleetBackend.Services;

public interface ICostCaculator
{
    float GetCost(DeliveryTask task, RobotStateDto robot);
}

public class CostCaculator : ICostCaculator
{
    private readonly IMapManager _mapManager;
    private readonly IPathFinder _pathFinder;

    public CostCaculator(IMapManager mapManager, IPathFinder pathFinder)
    {
        _mapManager = mapManager;
        _pathFinder = pathFinder;
    }

    public float GetCost(DeliveryTask task, RobotStateDto robot)
    {
        float distance = DistanceCost(task, robot);
        if (!float.IsFinite(distance))
        {
            Logger.Log($"Total Cost {robot.RobotId}: unreachable");
            return float.PositiveInfinity;
        }

        float battery = BatteryCost(robot);

        float totalCost = distance + battery;

        Logger.Log($"Total Cost {robot.RobotId}: " + totalCost);

        return totalCost;
    }

    private float DistanceCost(DeliveryTask task, RobotStateDto robot)
    {
        var robotNode = _mapManager.Graph.GetRobotNode(robot);

        if (robotNode == null) return float.PositiveInfinity;

        float distance = _pathFinder.GetShortestDistance(robotNode.NodeName, task.PickupLocation);

        if (!float.IsFinite(distance) || distance < 0f) return float.PositiveInfinity;

        float cost = Math.Clamp(distance / 10f, 0, 1);

        // Logger.Log($"Distance Cost {robot.RobotId} form {robotPoint.PointName} to {task.PickupLocation}: " + cost);

        return cost;
    }

    private float BatteryCost(RobotStateDto robot)
    {
        float battery = (float)robot.Battery;
        return 1f - battery / 100f;
    }
}