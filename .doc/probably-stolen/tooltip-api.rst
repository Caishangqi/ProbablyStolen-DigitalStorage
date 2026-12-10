================
公共 Tooltip API
================

API 4.0 通过 ``digital_storage:ui.v2`` 提供界面尺寸和提示服务. 调用方可以绑定普通文字提示, 或者把多个原生样式和 RGB 样式面板交给同一提示组排版. 网络查询和外部物品访问使用 ``digital_storage:api.v2``.

概念
====

``IUiExtensionService`` 负责创建提示组, 绑定控件提示和登记外部占用区域. ``IUiTooltip`` 表示一起定位和滚动的一组面板, ``UiTooltipPanel`` 负责一块面板的内容与样式. 面板先按 ``order`` 排序, 顺序相同时按 ID 排序.

``UiTooltipStyle.Native`` 使用游戏原生外观. RGB 样式接受 ``0x000000`` 到 ``0xFFFFFF`` 的边框色, 底色和普通文本默认色. 未指定的颜色沿用原生样式, 富文本中的显式颜色保留.

数据与资产
==========

服务定义位于 ``src/ProbablyStolen.DigitalStorage.Api/Client/IUiExtensionService.cs``, 提示组及面板契约位于同级的 ``Tooltips/`` 下. 无引擎依赖的布局与滚动模型位于 ``src/ProbablyStolen.DigitalStorage.Client/Tooltips/TooltipLayout.cs``. Platform 使用游戏的 ``PixelWindow`` 和 ``RichTextElement`` 绘制面板, RGB 边框复用 ``window_frame`` 资源.

服务只维护界面会话状态, 不保存物品内容或修改存档格式. 原生接口依据 Steam 的 ``26525552`` 和 ``26772488`` 两份程序集快照.

如何创建面板
============

在游戏主线程查询服务, 以 ``RectTransform`` 或 ``GameObject`` 为所有者创建提示, 然后添加面板.

.. code-block:: csharp

   var service = ModHelper.Lookup<IUiExtensionService>(
       UiExtensionServiceKeys.ModId, UiExtensionServiceKeys.ServiceKey);
   if (service == null) return;

   var tooltip = service.CreateTooltip(ownerRectTransform);
   var hint = tooltip.AddPanel("hint", 0);
   hint.SetText("操作说明");
   var details = tooltip.AddPanel("details", 10);
   details.SetStyle(UiTooltipStyle.Rgb(borderRgb: 0xC3A6FF));
   details.SetRichText(new RichTextBuilder(60).AddLine("详细信息"));
   tooltip.Show(anchorRect);

服务及键位于 ``ProbablyStolen.DigitalStorage.Api.Client``. 提示组及面板位于 ``ProbablyStolen.DigitalStorage.Api.Client.Tooltips``. ``Show`` 接受 ``RectTransform`` 锚点或 Unity 屏幕像素位置. ``Hide`` 收起提示并保留面板, ``Dispose`` 释放整个提示组. 修改 ``RichTextBuilder`` 后, 再调用 ``SetRichText`` 更新内容. 提示组的 Unity 所有者失活时收起提示, 销毁时释放提示组.

对能接收 UI 射线的控件, 可调用 ``BindTooltip(target, text)`` 绑定普通文字悬停提示. ``target`` 接受 ``RectTransform`` 或 ``GameObject``. 同一控件重新绑定后, 旧句柄不会移除新绑定. 控件销毁或释放句柄时解除绑定.

如何订阅界面尺寸
================

``CurrentMetrics`` 返回当前 ``UiMetricsSnapshot``. 游戏设置和视口首次应用前返回默认值. 使用 ``SubscribeMetrics(owner, callback)`` 订阅后续变化. 回调接收包含前后快照的 ``UiMetricsChangedEventArgs``. 销毁 Unity 所有者时由服务清理订阅. 普通 C# 所有者在结束使用时释放订阅句柄.

如何登记占用区域
================

1. 调用 ``RegisterObstacle(id, owner, provider)``. 使用模组独有的稳定 ID 并保存返回的句柄.
2. 提供器返回当前可见的 ``RectTransform`` 集合, 没有可用对象时返回空集合.
3. 在所属集成停用或不再使用这些区域时释放注册句柄.

提供器只读取界面状态. 无效或隐藏的矩形跳过, 提供器异常不会中断其他提示的绘制.

运行时行为
==========

布局器先测量全部面板, 再用共同坐标系比较锚点, 可用区域和占用矩形. 能够完整容纳且不重叠时优先使用下方或上方, 竖向无法容纳时才考虑侧方. 同一方向组内保留仍合法的上次位置, 上次侧排不会阻止恢复竖排.

超过可用高度的附加面板组使用一个裁剪视口和一个滚动偏移. 鼠标留在来源控件上时, Alt 加滚轮每格移动三行文字高度. 到达首尾时仍消费该组合键, 普通滚轮继续控制终端列表. 这种提示不拦截鼠标, 切换来源时回到顶部.

存储终端每帧调用代表物品的 ``GetTooltip`` 保留原生内容及模组钩子. 统一服务只布局自身创建的面板, 不移动原生物品提示或第三方面板.

Item Details 适配位于独立的 Compat 插件中, 通过公开徽章位置协议和内容物侧栏节点提供占用区域. 它不要求 ``ItemDetails.dll`` 编译引用或清单前置依赖. 模组运行时, 避让默认开启; 布局器每次读取当前可用的徽标位置, 因此徽标晚于模组资源阶段发布也能参与避让. 已保存的设置优先, 玩家可以在 Item Details 设置区关闭适配. 未经实机验证的版本各自保存开关值. 注册或运行时接入失败时, 设置项显示失败状态并禁用开关. 缺少 Item Details 或适配未启用时, 基础提示服务继续工作.

命令与工具
==========

提示组可用 ``TryConsumeScroll`` 处理自身的 Alt 滚轮输入. ``mise run test-client`` 验证布局和滚动模型. ``mise run build-game`` 使用本机游戏程序集编译完整解决方案, 不部署或启动游戏. Api 与 Platform 自动测试分别遵循受审输入和测试身份清单.

限制
====

自动测试与编译不证明 Unity 中的实际排版, 层级和第三方共存表现. 游戏内确认须覆盖目标 build 的屏幕边缘, UI 缩放, Alt 滚动与 Item Details 侧栏, 并遵循项目的隔离测试档流程.

本服务不接管游戏原生物品提示的滚动. 当外部界面占满可用区域时, 布局器优先保持自身视口在区域内并减少重叠, 无法保证所有面板完全互不遮挡. 内容物侧栏的节点识别随第三方版本变化, 识别不到时不提供该侧栏的占用区域.

另见
====

- :doc:`Probably Stolen API <index>`
- :doc:`数字库存与终端 <../digital-storage/inventory>`
