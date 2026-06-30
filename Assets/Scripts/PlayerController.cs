using System;
using LazySquirrelLabs.MinMaxRangeAttribute; // 💡 第三方自定义属性：允许在 Inspector 中配置一个范围区间
using UnityEngine;
using UnityEngine.InputSystem;
using UnityUtils; // 💡 工具库命名空间：提供 With() 等 Vector3 扩展方法

/// <summary>
/// 【核心逻辑】玩家控制器：消费 IInputReader 事件并驱动角色行为
/// 
/// 💡 架构定位：
/// 本类完全不直接引用 InputAction 或设备 API，仅通过 InputReader (SO) 获取输入。
/// 这实现了“输入采集”与“游戏逻辑”的彻底解耦。
/// 
/// ⚠️ RequireComponent 的意义：
/// 确保 AnimationController 一定存在，避免运行时 NullReferenceException。
/// 但注意：RequireComponent 仅在编辑器拖拽添加组件时生效，
/// 代码动态 AddComponent<PlayerController>() 不会自动补全依赖。
/// </summary>
[RequireComponent(typeof(AnimationController))]
public class PlayerController : MonoBehaviour
{
    // ═══════════════════════════════════════════
    // 🎛️ 序列化配置字段
    // ═══════════════════════════════════════════
    
    /// <summary>
    /// 跳跃力度区间：支持随机化以增加动作自然感
    /// 💡 MinMaxRange 属性让设计师可在 Inspector 中拖动滑块调整上下限
    /// 而非硬编码两个独立的 float 字段
    /// </summary>
    [SerializeField, MinMaxRange(1, 11)] private Vector2Int jumpForce;
    
    [SerializeField, Range(0, 10)] private float moveSpeed = 5;
    
    /// <summary>
    /// 玩家模型 Transform：用于独立控制旋转朝向
    /// 💡 为什么分离 model 和 controller？
    /// 控制器 transform 负责物理位移，model 负责视觉表现。
    /// 这样可以在不改变碰撞体位置的情况下播放转身动画、倾斜等视觉效果。
    /// </summary>
    [SerializeField] private Transform playerModel;
    
    /// <summary>
    /// 输入读取器引用：指向项目中的 InputReader ScriptableObject 资产
    /// ⚠️ 类型为具体类 InputReader 而非接口 IInputReader：
    /// 因为需要调用 EnablePlayerActions()，该方法未在接口中定义。
    /// 若追求完全解耦，应将 EnablePlayerActions() 提升至 IInputReader 接口。
    /// </summary>
    [SerializeField] private InputReader input;
    
    // ═══════════════════════════════════════════
    // 📢 对外暴露的行为事件（供动画/音效/UI 订阅）
    // ═══════════════════════════════════════════
    
    /// <summary>
    /// 跳跃触发事件：携带跳跃方向向量
    /// 💡 delegate { } 空委托初始化：避免 Invoke 前的 null 检查
    /// </summary>
    public event Action<Vector3> OnJump = delegate { };
    
    /// <summary>
    /// 落地事件：通知外部系统（如着陆粒子、音效）
    /// </summary>
    public event Action<Vector3> OnLand = delegate { };

    // ═══════════════════════════════════════════
    // 🔧 内部状态
    // ═══════════════════════════════════════════
    
    private Camera mainCamera;
    
    /// <summary>
    /// 缓存的移动输入向量（由事件回调写入，由 Update 读取）
    /// 💡 这是“事件驱动输入 + 轮询式物理”混合模式的关键桥梁：
    /// 输入事件可能在任意时刻触发，但物理移动必须在 Update/FixedUpdate 中执行。
    /// 此变量充当了两者之间的线程安全缓冲区（单线程下）。
    /// </summary>
    private Vector3 moveInput;
    
    // 💡 已废弃字段：属于 PlayerInput Component 工作流的残留
    private PlayerInput playerInput;

    /// <summary>
    /// 公开当前移动速度向量：供 AnimationController 读取以驱动动画混合树
    /// </summary>
    public Vector3 GetMovementVelocity() => moveInput;

    // ═══════════════════════════════════════════
    // ⚙️ 生命周期与输入绑定
    // ═══════════════════════════════════════════
    
    private void Start()
    {
        mainCamera = Camera.main; // ⚠️ Camera.main 有性能开销，生产环境应缓存或注入
        
        // ──────────────────────────────────────
        // 📜 被注释的代码：PlayerInput Component 工作流
        // ──────────────────────────────────────
        // playerInput = GetComponent<PlayerInput>();
        // playerInput.onActionTriggered += HandleInputAction;
        //
        // ❌ 缺点：onActionTriggered 是全局回调，所有 Action 都走同一个方法
        //    需要用 switch(context.action.name) 分发，字符串匹配易出错且无编译期检查
        
        // ✅ 当前方案：ScriptableObject Event Bridge 工作流
        // 订阅强类型 C# 事件，每个 Action 有独立的回调，零字符串依赖
        input.Move += direction => moveInput = direction;
        
        input.Jump += isJumpKeyPressed =>
        {
            if (isJumpKeyPressed)
                Jump();
            else
                Land();
        };
        
        // 💡 关键步骤：激活输入映射
        // 必须在订阅事件之后调用，否则可能丢失启用瞬间的输入
        input.EnablePlayerActions();
    }
    
    /// <summary>
    /// 📜 被注释的旧版回调处理器（PlayerInput 工作流残留）
    /// 
    /// ❌ 问题清单：
    /// 1. 字符串 "Move"/"Jump" 无编译期保护，重命名 Action 后静默失效
    /// 2. WasPressedThisFrame() 在 onActionTriggered 中不可靠
    ///    （该回调在 Performed 阶段触发，而非 Started）
    /// 3. 所有 Action 挤在一个方法里，违反单一职责原则
    /// </summary>
    private void HandleInputAction(InputAction.CallbackContext context)
    { 
        switch (context.action.name)
        {
            case "Move":
                moveInput = context.ReadValue<Vector2>();
                break;
            case "Jump":
                if (context.action.WasPressedThisFrame())
                    Jump();
                break;
        }
    }

    // ═══════════════════════════════════════════
    // 📜 被注释的代码：Direct Device Read 工作流
    // ═══════════════════════════════════════════
    // private void Update()
    // {
    //     Gamepad gamepad = Gamepad.current;
    //     if (gamepad == null) return;
    //     moveInput = gamepad.leftStick.ReadValue();
    //     Move(CalculateMovementDirection());
    //     if (gamepad.buttonSouth.wasPressedThisFrame) Jump();
    // }
    //
    // ❌ 致命缺陷：
    // 1. 硬编码设备类型：键盘/触屏用户完全无法操作
    // 2. 绕过 Input Action 抽象层：失去重映射、组合键、阈值等全部功能
    // 3. Gamepad.current 每帧查询有微小开销
    // 4. 无法支持多玩家本地同屏
    
    // ═══════════════════════════════════════════
    // ✅ 当前 Update：纯逻辑驱动，零输入API调用
    // ═══════════════════════════════════════════
    private void Update()
    {
        Move(CalculateMovementDirection());
    }

    // ═══════════════════════════════════════════
    // 📜 遗留的 CallbackContext 参数方法
    // ═══════════════════════════════════════════
    
    /// <summary>
    /// ⚠️ 死代码警告：此方法接受 CallbackContext 参数，
    /// 但当前事件驱动工作流中 Move 事件传递的是 Vector2。
    /// 这是从 SendMessages/InvokeUnityEvents 工作流迁移时的残留。
    /// 🔧 建议删除，避免误导后续维护者。
    /// </summary>
    public void Move(InputAction.CallbackContext context)
    {
        moveInput = context.ReadValue<Vector2>();
    }
    
    /// <summary>
    /// ⚠️ 同上：死代码残留。
    /// 当前跳跃逻辑已由 lambda 表达式直接处理，此方法不再被调用。
    /// </summary>
    public void Jump(InputAction.CallbackContext context)
    {
        if (context.action.WasPressedThisFrame())
        {
            Jump();
        }
    }

    // ═══════════════════════════════════════════
    // 🏃 移动与朝向逻辑
    // ═══════════════════════════════════════════
    
    /// <summary>
    /// 执行移动：包含死区过滤与朝向对齐
    /// 
    /// 💡 sqrMagnitude > 0.01f 而非 magnitude > 0.1f：
    /// sqrMagnitude 避免了开方运算（sqrt），性能更优。
    /// 0.01f 对应约 0.1 的死区阈值，过滤摇杆漂移噪声。
    /// 
    /// ⚠️ 运动学移动警告：
    /// transform.position += ... 是直接修改位置，绕过物理引擎。
    /// 适用于纯 kinematic 角色；若使用 Rigidbody，应改为 rb.MovePosition()
    /// 并在 FixedUpdate 中执行。
    /// </summary>
    private void Move(Vector3 direction)
    {
        if (direction.sqrMagnitude > 0.01f)
        {
            // 💡 模型朝向与控制器位移分离的经典实现
            playerModel.rotation = Quaternion.LookRotation(direction);
            transform.position += direction * (Time.deltaTime * moveSpeed);
        }
    }
    
    /// <summary>
    /// 相机相对移动方向计算
    /// 
    /// 💡 With(y: 0) 扩展方法的作用：
    /// 将相机前/右向量投影到水平面，消除俯仰角对移动方向的影响。
    /// 否则当相机俯视时，角色会向地面移动而非水平前进。
    /// 
    /// ⚠️ 未归一化隐患：
    /// cameraForward 和 cameraRight 在 y=0 投影后长度可能不为 1，
    /// 导致斜向移动速度略快于轴向移动。
    /// 🔧 修复：return (...).normalized; 或在 Move() 中统一归一化。
    /// </summary>
    private Vector3 CalculateMovementDirection()
    {
        Vector3 cameraForward = mainCamera.transform.forward.With(y: 0);
        Vector3 cameraRight = mainCamera.transform.right.With(y: 0);
        
        return cameraForward * moveInput.y + cameraRight * moveInput.x;
    }

    // ═══════════════════════════════════════════
    // 🦘 跳跃与落地
    // ═══════════════════════════════════════════
    
    /// <summary>
    /// 触发跳跃：力度从配置的区间中随机取值
    /// 💡 Random() 是 Vector2Int 的扩展方法，返回 [min, max] 范围内的随机整数
    /// 随机力度让连续跳跃不显得机械，提升手感
    /// </summary>
    public void Jump() => OnJump.Invoke(Vector3.up * jumpForce.Random());
    
    /// <summary>
    /// 触发落地事件
    /// ⚠️ 语义疑问：Land() 在 Jump 按键释放时调用，
    /// 但"释放跳跃键"≠"角色落地"。真正的落地应由地面检测/GroundCheck 触发。
    /// 此处更像是"CancelJump"或"StopJumpCharge"。
    /// 🔧 建议重命名为 CancelJump() 或拆分为独立的 GroundCheck 系统。
    /// </summary>
    public void Land() => OnLand.Invoke(Vector3.zero);
}