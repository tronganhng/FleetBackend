using FleetBackend.Models;
using FleetBackend.Services;
using FleetBackend.Services.Map;
using FleetBackend.Services.Task;
using Microsoft.Extensions.Logging.Abstractions;

namespace FleetBackend.Tests;

public class CostCaculatorTests
{
    [Fact]
    public void GetCost_ReturnsPositiveInfinity_WhenNoPathExistsInDisconnectedGraph()
    {
        var graph = new InMemoryGraphManager(
            new[]
            {
                Node("isolated", floor: 1, x: 0, y: 0),
                Node("room1", floor: 1, x: 5, y: 0),
            },
            Array.Empty<MapLaneDto>());
        var map = new StubMapManager(graph);
        var pathFinder = new AStarPathFinder(map);
        var calculator = new CostCaculator(map, pathFinder);

        var robot = new RobotStateDto { RobotId = "R1", Floor = 1, X = 0, Y = 0, Battery = 100 };
        var task = new DeliveryTask { PickupLocation = "room1", Destination = "room1" };

        float cost = calculator.GetCost(task, robot);

        Assert.True(float.IsPositiveInfinity(cost));
    }

    [Fact]
    public void GetCost_ReturnsPositiveInfinity_WhenRobotNodeCannotBeResolved()
    {
        var graph = new InMemoryGraphManager(
            new[] { Node("room1", floor: 1, x: 0, y: 0) },
            Array.Empty<MapLaneDto>());
        var map = new StubMapManager(graph);
        var calculator = new CostCaculator(map, new AStarPathFinder(map));

        var robot = new RobotStateDto { RobotId = "R1", Floor = 99, X = 0, Y = 0, Battery = 100 };
        var task = new DeliveryTask { PickupLocation = "room1", Destination = "room1" };

        float cost = calculator.GetCost(task, robot);

        Assert.True(float.IsPositiveInfinity(cost));
    }

    [Fact]
    public void GetCost_ComputesNormalizedDistanceAndBatteryWithinRange()
    {
        var graph = new InMemoryGraphManager(
            new[]
            {
                Node("room1", floor: 1, x: 0, y: 0),
                Node("room2", floor: 1, x: 4, y: 0),
            },
            new[] { new MapLaneDto { StartNode = "room1", EndNode = "room2", Distance = 4f } });
        var map = new StubMapManager(graph);
        var calculator = new CostCaculator(map, new AStarPathFinder(map));

        var robot = new RobotStateDto { RobotId = "R1", Floor = 1, X = 0, Y = 0, Battery = 80 };
        var task = new DeliveryTask { PickupLocation = "room2", Destination = "room1" };

        float cost = calculator.GetCost(task, robot);

        Assert.Equal(0.6f, cost, precision: 5);
    }

    [Fact]
    public void GetCost_ClampsFiniteDistanceAtTenUnits()
    {
        var graph = new InMemoryGraphManager(
            new[]
            {
                Node("room1", floor: 1, x: 0, y: 0),
                Node("room2", floor: 1, x: 25, y: 0),
            },
            new[] { new MapLaneDto { StartNode = "room1", EndNode = "room2", Distance = 25f } });
        var map = new StubMapManager(graph);
        var calculator = new CostCaculator(map, new AStarPathFinder(map));

        var robot = new RobotStateDto { RobotId = "R1", Floor = 1, X = 0, Y = 0, Battery = 50 };
        var task = new DeliveryTask { PickupLocation = "room2", Destination = "room1" };

        float cost = calculator.GetCost(task, robot);

        Assert.Equal(1.5f, cost, precision: 5);
    }

    [Fact]
    public void Scheduler_SkipsUnreachableFullBatteryRobot_AndAssignsReachableCandidate()
    {
        var graph = new InMemoryGraphManager(
            new[]
            {
                Node("isolated", floor: 1, x: 100, y: 0),
                Node("room1", floor: 1, x: 0, y: 0),
                Node("room2", floor: 1, x: 8, y: 0),
            },
            new[] { new MapLaneDto { StartNode = "room1", EndNode = "room2", Distance = 8f } });
        var map = new StubMapManager(graph);
        var calculator = new CostCaculator(map, new AStarPathFinder(map));
        var eventBus = new EventBus();
        var taskManager = new StubTaskManager();
        var executeManager = new StubTaskExecuteManager();
        var robotManager = new StubRobotManager(new[]
        {
            new RobotStateDto { RobotId = "R_unreachable", Floor = 1, X = 100, Y = 0, Battery = 100, Status = RobotStatus.Idle },
            new RobotStateDto { RobotId = "R_reachable", Floor = 1, X = 0, Y = 0, Battery = 40, Status = RobotStatus.Idle },
        }, map, eventBus);

        var scheduler = new Scheduler(
            robotManager, map, executeManager, taskManager, calculator,
            NullLogger<Scheduler>.Instance, eventBus);

        var task = new DeliveryTask { TaskId = "T1", PickupLocation = "room2", Destination = "room1", Status = Models.TaskStatus.Pending };
        taskManager.Add(task);

        scheduler.OnTaskCreated(new TaskCreatedEvent(task));

        Assert.Equal("R_reachable", task.AssignedRobotId);
        Assert.Equal("T1", executeManager.LastExecutedTaskId);
    }

    [Fact]
    public void Scheduler_LeavesTaskPending_WhenAllIdleRobotsAreUnreachable()
    {
        var graph = new InMemoryGraphManager(
            new[]
            {
                Node("isolated", floor: 1, x: 100, y: 0),
                Node("room2", floor: 1, x: 0, y: 0),
            },
            Array.Empty<MapLaneDto>());
        var map = new StubMapManager(graph);
        var calculator = new CostCaculator(map, new AStarPathFinder(map));
        var eventBus = new EventBus();
        var taskManager = new StubTaskManager();
        var executeManager = new StubTaskExecuteManager();
        var robotManager = new StubRobotManager(new[]
        {
            new RobotStateDto { RobotId = "R_unreachable", Floor = 1, X = 100, Y = 0, Battery = 100, Status = RobotStatus.Idle },
        }, map, eventBus);

        var scheduler = new Scheduler(
            robotManager, map, executeManager, taskManager, calculator,
            NullLogger<Scheduler>.Instance, eventBus);

        var task = new DeliveryTask { TaskId = "T1", PickupLocation = "room2", Destination = "room2", Status = Models.TaskStatus.Pending };
        taskManager.Add(task);

        scheduler.OnTaskCreated(new TaskCreatedEvent(task));

        Assert.Null(task.AssignedRobotId);
        Assert.Equal(Models.TaskStatus.Pending, task.Status);
        Assert.Null(executeManager.LastExecutedTaskId);
    }

    private static MapNodeDto Node(string name, int floor, float x, float y) => new()
    {
        NodeName = name,
        Floor = floor,
        NodeType = NodeType.Room,
        Position = new[] { x, y }
    };

    private sealed class InMemoryGraphManager : IGraphManager
    {
        private readonly List<MapNodeDto> _nodes;
        private readonly List<MapLaneDto> _lanes;

        public InMemoryGraphManager(IEnumerable<MapNodeDto> nodes, IEnumerable<MapLaneDto> lanes)
        {
            _nodes = nodes.ToList();
            _lanes = lanes.ToList();
        }

        public bool HasNode(string nodeName) => _nodes.Any(n => n.NodeName == nodeName);
        public MapNodeDto GetNode(string nodeName) => _nodes.First(n => n.NodeName == nodeName);
        public IEnumerable<MapNodeDto> GetNodesBy(NodeType nodeType) => _nodes.Where(n => n.NodeType == nodeType);
        public IEnumerable<MapLaneDto> GetConnectedLanes(string nodeName) => _lanes.Where(l => l.StartNode == nodeName || l.EndNode == nodeName);

        public MapNodeDto? GetRobotNode(RobotStateDto robot)
        {
            MapNodeDto? nearest = null;
            double minDist = double.MaxValue;
            foreach (var n in _nodes)
            {
                if (n.Floor != robot.Floor || n.Position.Length < 2) continue;
                double dx = robot.X - n.Position[0];
                double dy = robot.Y - n.Position[1];
                double d = dx * dx + dy * dy;
                if (d < minDist) { minDist = d; nearest = n; }
            }
            return nearest;
        }
    }

    private sealed class StubMapManager : IMapManager
    {
        public IGraphManager Graph { get; }
        public IDockManager Dock { get; } = new DockManager();
        public StubMapManager(IGraphManager graph) => Graph = graph;
        public void Clear() { }
    }

    private sealed class StubRobotManager : IRobotManager
    {
        private readonly List<Robot> _robots;

        public StubRobotManager(IEnumerable<RobotStateDto> states, IMapManager map, IEventBus eventBus)
        {
            _robots = states.Select(s => new Robot(s, map, eventBus, null!, new System.Text.Json.JsonSerializerOptions())).ToList();
        }

        public string RegisterRobot(RobotStateDto state) => throw new NotImplementedException();
        public void UpdateRobotState(RobotStateDto state) => throw new NotImplementedException();
        public IEnumerable<Robot> GetAllRobots() => _robots;
        public Robot? GetRobot(string id) => _robots.FirstOrDefault(r => r.State.RobotId == id);
        public void Clear() => _robots.Clear();
    }

    private sealed class StubTaskManager : ITaskManager
    {
        private readonly List<DeliveryTask> _tasks = new();

        public void Add(DeliveryTask task) => _tasks.Add(task);
        public DeliveryTask CreateTask(DeliveryTask task) => throw new NotImplementedException();
        public DeliveryTask? GetTask(string taskId) => _tasks.FirstOrDefault(t => t.TaskId == taskId);
        public IEnumerable<DeliveryTask> GetAllTasks() => _tasks;
        public IEnumerable<DeliveryTask> GetPendingTasks() => _tasks.Where(t => t.Status == Models.TaskStatus.Pending);
        public void AssignTaskToRobot(DeliveryTask task, RobotStateDto robotState)
        {
            task.AssignedRobotId = robotState.RobotId;
            task.Status = Models.TaskStatus.Assigned;
        }
        public void UpdateTaskStatus(string taskId, Models.TaskStatus status) { }
        public void ResetTask(DeliveryTask task) { }
        public void CancelTask(DeliveryTask task) { }
        public void Clear() => _tasks.Clear();
    }

    private sealed class StubTaskExecuteManager : ITaskExecuteManager
    {
        public string? LastExecutedTaskId { get; private set; }
        public void ExecuteTask(DeliveryTask task) => LastExecutedTaskId = task.TaskId;
        public bool RemoveExecutor(string robotId) => false;
        public void OnRobotArrived(string robotId) { }
        public void OnElevatorArrived(string elevatorId, int floor) { }
        public void OnRobotFloorReady(string robotId, string requestId, RobotFloorReadyPayload payload) { }
        public void ResetSession(Action clearSessionState) => clearSessionState();
        public void Clear() => LastExecutedTaskId = null;
    }
}
