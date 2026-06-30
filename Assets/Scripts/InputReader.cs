using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
// 💡 引入静态类以直接使用生成的 IPlayerActions 接口和 InputSystem_Actions 类
// 避免在代码中反复书写冗长的命名空间前缀
using static InputSystem_Actions;

/// <summary>
/// 【架构契约】输入读取器接口
/// 
/// 💡 设计意图：
/// 将“输入数据的获取”与“输入系统的底层实现”彻底解耦。
/// 玩家控制器（PlayerController）只依赖此接口，而不依赖具体的 InputReader 类。
/// 
/// ✅ 核心收益：
/// 1. 单元测试友好：测试时可注入 MockInputReader，无需真实输入设备
/// 2. 支持多套输入方案切换：如无缝切换键盘/手柄/触屏配置
/// 3. 符合依赖倒置原则（DIP）
/// </summary>
public interface IInputReader
{
    /// <summary>
    /// 每帧轮询的移动方向（适用于物理更新或连续移动逻辑）
    /// </summary>
    Vector2 Direction { get; }
    
    /// <summary>
    /// 启用玩家相关的输入动作映射
    /// </summary>
    void EnablePlayerActions();
}

/// <summary>
/// 【核心中枢】基于 ScriptableObject 的输入读取器
/// 
/// 💡 为什么选择 ScriptableObject 而非 MonoBehaviour？
/// 1. 全局单例语义：作为资产存在于项目中，天然跨场景持久化
/// 2. 零场景依赖：不需要挂载到任何 GameObject 上，避免生命周期管理混乱
/// 3. 数据驱动：可在 Inspector 中直接预览和调试输入状态
/// 4. 多实例隔离：不同角色可引用不同的 InputReader 资产实现独立输入
/// 
/// ⚠️ 关键实现细节：
/// 同时实现了 IPlayerActions（由 .inputactions 自动生成）和自定义 IInputReader
/// 这是连接“Unity 输入系统回调”与“游戏业务逻辑事件”的桥梁
/// </summary>
[CreateAssetMenu(fileName = "InputReader", menuName = "Input/InputReader")]
public class InputReader : ScriptableObject, IPlayerActions, IInputReader
{
    // ═══════════════════════════════════════════
    // 🎯 对外暴露的 C# 事件（游戏逻辑订阅这些事件）
    // ═══════════════════════════════════════════
    
    /// <summary>
    /// 移动事件：当移动输入变化时触发
    /// ⚠️ delegate { } 空委托初始化技巧：
    /// 避免每次 Invoke 前都要做 null 检查，简化调用方代码
    /// </summary>
    public event UnityAction<Vector2> Move = delegate { };
    
    /// <summary>
    /// 跳跃事件：传递 bool 表示按下(true)或释放(false)
    /// 💡 使用 UnityAction 而非 System.Action：
    /// 兼容 Unity 序列化系统与 Inspector 中的事件绑定
    /// </summary>
    public event UnityAction<bool> Jump = delegate { };

    // ═══════════════════════════════════════════
    // 🔧 内部输入系统引用
    // ═══════════════════════════════════════════
    
    /// <summary>
    /// 自动生成的 Input Actions 包装类实例
    /// ⚠️ 注意：此字段未标记 [SerializeField]
    /// 意味着它在运行时通过 EnablePlayerActions() 动态创建
    /// 若需在 Inspector 中指定预设资产，应改为 [SerializeField] private InputSystem_Actions inputActions;
    /// </summary>
    public InputSystem_Actions inputActions;
    
    // ═══════════════════════════════════════════
    // 📊 IInputReader 接口实现（轮询式 API）
    // ═══════════════════════════════════════════
    
    /// <summary>
    /// 实时读取移动向量（无缓存，每帧调用都会查询底层设备）
    /// 💡 适用场景：FixedUpdate 中的物理移动、相机跟随等需要连续值的逻辑
    /// </summary>
    public Vector2 Direction => inputActions.Player.Move.ReadValue<Vector2>();
    
    /// <summary>
    /// 实时查询跳跃键是否处于按住状态
    /// 💡 IsPressed() vs ReadValue<float>()：
    /// IsPressed() 包含按钮的按压阈值处理，比原始浮点值更可靠
    /// </summary>
    public bool IsJumpKeyPressed => inputActions.Player.Jump.IsPressed();
    
    // ═══════════════════════════════════════════
    // ⚙️ 生命周期管理
    // ═══════════════════════════════════════════
    
    /// <summary>
    /// 启用玩家输入动作并注册回调
    /// 
    /// ⚠️ 延迟初始化模式：
    /// ScriptableObject 的构造函数/Awake 不可靠（域重载时会丢失状态）
    /// 因此采用首次调用时初始化的策略
    /// 
    /// 🔒 SetCallbacks(this) 的作用：
    /// 将当前 InputReader 实例注册为 Player ActionMap 的回调接收者
    /// 所有 OnMove/OnJump 等方法才会被输入系统调用
    /// </summary>
    public void EnablePlayerActions()
    {
        if (inputActions == null)
        {
            inputActions = new InputSystem_Actions();
            // 💡 关键步骤：建立回调链路
            // IPlayerActions 接口的所有 OnXxx 方法由此处激活
            inputActions.Player.SetCallbacks(this);
        }
        inputActions.Enable();
    }
    
    // ═══════════════════════════════════════════
    // 🔄 IPlayerActions 回调实现（事件驱动 API）
    // ═══════════════════════════════════════════
    
    /// <summary>
    /// 移动输入回调：将底层 CallbackContext 转换为业务层 Vector2 事件
    /// 
    /// 💡 事件驱动 vs 轮询的选择：
    /// - Move 同时提供了轮询(Direction)和事件(Move)两种方式
    /// - 事件适合 UI 响应、动画触发等离散逻辑
    /// - 轮询适合物理模拟等连续逻辑
    /// - 两者共存让使用者按需选择，这是优秀 API 设计的体现
    /// </summary>
    public void OnMove(InputAction.CallbackContext context)
    {
        Move.Invoke(context.ReadValue<Vector2>());
    }

    /// <summary>
    /// 跳跃输入回调：区分按下与释放阶段
    /// 
    /// ⚠️ 为什么不用 Started/Performed/Canceled 三阶段？
    /// 对于按钮类输入，Started=按下，Canceled=释放
    /// Performed 在按钮场景中通常与 Started 同时触发（除非设置了 Press Point）
    /// 简化为两阶段足以覆盖绝大多数跳跃逻辑（起跳/取消蓄力等）
    /// 
    /// 💡 context.phase 的重要性：
    /// 永远不要假设回调只在某个特定阶段触发
    /// 显式检查 phase 是防御性编程的必要手段
    /// </summary>
    public void OnJump(InputAction.CallbackContext context)
    {
        switch (context.phase)
        {
            case InputActionPhase.Started:
                Jump.Invoke(true);
                break;
            case InputActionPhase.Canceled:
                Jump.Invoke(false);
                break;
            // 💡 故意忽略 Performed 阶段：
            // 对于数字按钮，Performed 与 Started 语义重复
            // 若是模拟扳机(Trigger)，才需要处理 Performed 的连续值
        }
    }

    // ═══════════════════════════════════════════
    // 📋 未使用的回调桩方法
    // ═══════════════════════════════════════════
    // ⚠️ IPlayerActions 接口要求实现所有方法
    // 即使当前项目未使用，也必须提供空实现以满足编译器
    // 
    // 💡 改进建议：
    // 若 .inputactions 文件频繁变更导致大量无用回调，
    // 可考虑使用 partial class 将未使用方法拆分到单独文件
    // 或使用 Source Generator 自动生成默认空实现
    
    public void OnLook(InputAction.CallbackContext context) { }
    public void OnAttack(InputAction.CallbackContext context) { }
    public void OnInteract(InputAction.CallbackContext context) { }
    public void OnCrouch(InputAction.CallbackContext context) { }
    public void OnPrevious(InputAction.CallbackContext context) { }
    public void OnNext(InputAction.CallbackContext context) { }
    public void OnSprint(InputAction.CallbackContext context) { }
}