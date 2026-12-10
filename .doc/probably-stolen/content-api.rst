================
公共内容 API
================

``content.v2`` 是 Digital Storage 提供的内容接口. 它集中收集顾客, 模块栏和终端功能的代码注册, 并提供只读注册表和模块栏实例操作. ``ApiMajorVersion`` 报告公共 API 版本 ``4``, ``ApiMinorVersion`` 报告内容服务的次版本 ``1``.

概念
====

公共契约位于 ``ProbablyStolen.DigitalStorage.Api`` 和 ``ProbablyStolen.DigitalStorage.Api.Core``. ``Api.Core`` 中的标识符, 注册表和值类型只使用 BCL. Client 对 ``Api.Core`` 的直接引用用于公共值和注册表身份; 游戏和 Unity 类型仍留在 Platform 和 Mod 边界.

注册表按 composition 生命周期拥有. 注册期间可以创建注册表, 附加 ``DeferredRegister<T>`` 并注册工厂. 资源加载阶段完成后, 注册表冻结为只读视图. 外部模组不能在冻结后写入, 也不能把上一个游戏或窗口生命周期的句柄继续使用.

如何提交代码注册
================

外部模组在自己的启用回调中登记自己的 namespace. 从属于该模组的程序集直接调用 ``RegisterBatch``. 资源就绪后, Digital Storage 通过加载器核对提交程序集属于该 namespace 且模组仍在运行, 再求值延迟工厂. 内置注册表的键在 ``DigitalStorageRegistries`` 中, 作用与 NeoForge 的 ``Registries.ITEM`` 相同. ``DeferredRegister<T>.Create(batch.Registries, key, modId)`` 取得注册器, ``Register(path, factory)`` 登记条目:

.. code-block:: csharp

   content.Bootstrap.RegisterBatch("example_mod", batch =>
   {
       var customers = DeferredRegister<CustomerDefinition>.Create(
           batch.Registries, DigitalStorageRegistries.Customer, "example_mod");
       customers.Register("courier", () => new CustomerDefinition(CreateCourier, "example_mod:courier"));

       var bays = DeferredRegister<ModuleBayDefinition>.Create(
           batch.Registries, DigitalStorageRegistries.ModuleBayDefinition, "example_mod");
       bays.Register("crate", id => new ModuleBayDefinition(id.ToString(), stages));
   });

``Register`` 的工厂可以不带参数, 也可以接收完整的条目 ID. 模块栏定义和提供者自带 ``Id``, 必须等于条目 ID; 每个原生物品只能有一个模块栏绑定. 顾客定义不带 ID, 由条目 ID 决定, 在游戏顾客目录中写作 ``namespace.path``; 顾客条目的 namespace 必须是登记它的模组.

自定义注册表在 ``NewRegistry`` 回调中声明, 只声明一次:

.. code-block:: csharp

   content.Bootstrap.RegisterBatch("example_mod", batch =>
   {
       var registryId = Identifier.Parse("example_mod:values");
       batch.Registries.NewRegistry += e => e.Create<ExampleValue>(registryId);
       var deferred = DeferredRegister<ExampleValue>.Create(batch.Registries, registryId);
       deferred.Register("sample", () => new ExampleValue("sample"));
   });

``DeferredRegister<T>`` 的工厂在注册阶段求值一次. 同一 owner 的其他 batch 及其他模组可以通过该表的 ID 提交条目; 其他模组调用 ``Create(batch.Registries, registryId, "another_mod")`` 时, 第三个参数指定条目的 namespace. 重复表声明和重复条目 ID 会失败.

所有贡献先暂存, 校验成功后才绑定 holder 并冻结共享注册表. binding 可以引用其他 owner 的 definition 和 provider, 不受 owner 名称排序影响. owner 的任一 batch 失败时丢弃该 owner 的全部贡献, 再排除引用失效内容的贡献. 独立的有效 owner 继续处理. batch 回调结束后, 保留的注册句柄和 deferred register 不能再添加内容; 阶段回调结束后事件对象也不能再写入.

注册表冻结后, 内置注册表自动把条目接入游戏, 贡献模组不需要也不应自己写入游戏目录. 顾客注册表把每个顾客加入游戏顾客目录 ``StoreClientListDict.storeClientDict``, 因此按 ID 创建顾客的原版路径 (未来顾客队列, 调试 Customer Viewer) 能找到它; 设置了肖像时, 每次创建前把肖像放入游戏的顾客精灵字典并设为该顾客的 ``spriteName``, 肖像缺失时不创建顾客. 原生 ID 已被原版或其他模组占用的顾客不接入并记录警告. 顾客何时来访仍由登记它的模组在 ``OnGenerateCustomer*`` 钩子中决定.

如何注册终端功能
================

终端动作使用 ``UiActionDefinition`` 注册, 功能组使用 ``UiActionGroupDefinition`` 注册. 公共模型位于 ``ProbablyStolen.DigitalStorage.Api.Client``. 条目放在左栏或右栏, 也可以放入具名功能组. ``UiActionGroupDefinition.MoreFunctionsId`` 是内置的 ``digital_storage:more_functions`` 组.

.. code-block:: csharp

   const string modId = "example_mod";
   var active = false;
   var storage = UiActionScope.View("storage");
   content.Bootstrap.RegisterBatch(modId, batch =>
   {
       var groups = DeferredRegister<UiActionGroupDefinition>.Create(
           batch.Registries, DigitalStorageRegistries.UiTerminalActionGroup, modId);
       var group = groups.Register("tools", () => new UiActionGroupDefinition(
           TerminalRailSide.Right, storage, 30,
           _ => new UiActionState(UiActionIcon.Functions, "Example tools")));

       var actions = DeferredRegister<UiActionDefinition>.Create(
           batch.Registries, DigitalStorageRegistries.UiTerminalAction, modId);
       actions.Register("toggle", () => new UiActionDefinition(
           UiActionPlacement.Group(group.Key.EntryId), storage, 0,
           _ => new UiActionState(active ? UiActionIcon.ToggleOn : UiActionIcon.ToggleOff,
               active ? "Disable example tool" : "Enable example tool"),
           _ => active = !active));
   });

组和动作使用登记者的 namespace, 两个注册表 的条目 ID 不能重名. 动作可引用其他模组登记的组. 未知组 ID 会使所属模组的贡献失效. 其他贡献模组被排除后, 依赖其组的动作也会重新校验. 功能组入口与同一作用域中的栏位按钮按 ``order`` 和 ID 排序, 组内成员单独排序. 组内至少有一个可见成员时才显示组入口.

``UiActionGroupDefinition`` 的 ``layout`` 接受 ``UiActionGroupLayout``. 默认值 ``Default`` 在左栏优先向外竖排, 在右栏优先向内横排. ``OutwardVerticalFirst`` 优先使用最多三项一列的竖排, 无法放下完整面板时改试横排. ``InwardHorizontalFirst`` 优先向栏位内横排并换行, 内侧放不下一项时改试外侧横排. 未定义的枚举值会被拒绝. 横排面板超出视口高度时提供翻页. 两侧都不能容纳一项时组保持收起.

``UiActionScope.AllViews`` 适用于顶层视图. ``View("storage")`` 限于库存视图, ``Screen("display.settings")`` 限于指定顶层子页. 成员同时受所属组的作用域约束. ``requiredModuleId`` 可要求当前终端安装特定原生模块 ID, 例如 ``example_mod.scanner``. 这些注册表 仅为已有视图和子页添加功能栏入口.

状态回调每次返回一个 ``UiActionState``, 同时提供显隐, 启用状态, 内置图标和提示文本. 上下文包含当前视图 ID, 顶层子页 ID, 子页深度和已装模块 ID 的只读快照. 绘制和点击分别读取最新状态. 点击还会复核所属模组是否运行, 所需模块是否安装, 以及当前作用域和组是否可用. 不可见项不绘制, 禁用项不响应点击. 状态或点击回调抛出异常时只跳过对应贡献并记录诊断. 贡献方可本地化提示文本, 并从 ``UiActionIcon`` 选择图标.

如何读取注册内容
================

资源加载完成并冻结后, 通过 ``ModuleBays``, ``ModuleBayBindings``, ``Customers`` 或 ``GetRegistry<T>(id)`` 读取同一份只读注册表. 自定义注册表的 ID 使用声明 owner 的 namespace, 条目可以来自多个 owner. 注册表按 ID 稳定迭代; 释放权由组合根持有, 消费者不释放注册表. 读取到的值不提供对原生物品或存档的所有权.

模块栏实例通过 ``ModuleBaysApi`` 访问:

- ``Initialize`` 幂等地初始化新建或恢复的物品.
- ``GetState`` 返回当前阶段, 定义, 上限和不可用原因.
- ``CanExpand`` 只检查下一阶段是否可用.
- ``Expand`` 只提交布局和阶段变化, 不消耗工具包, 不负责增加物品价值.
- ``TryUseKit`` 在原生后端处理工具包材料. 材料提交结果不确定时返回 ``ConsumptionUncertain``.

``IDigitalStorageContentApi`` 和 ``IModuleBayApi`` 的返回值是状态或结果对象, 不是第二份物品库存. 原生状态, 材料和窗口更新仍由 Platform 适配层负责.

运行时行为
==========

模组启用时, Digital Storage 公开 bootstrap, 收集自身和外部模组的代码贡献. 在 ``OnModAssetsLoaded`` 阶段创建内置注册表, 验证引用后冻结, 再运行内置注册表的接入回调; 这一步早于任何读档. 停用时服务撤回并释放句柄, 顾客目录和精灵字典中由本模组写入的条目被移除, 订阅者应同步释放自己的订阅.

注册内容属于模组配置, 不属于玩家存档状态. 当前没有游戏内热加载, 已冻结内容不能覆盖或降级. Probably Stolen 只允许按显式路径读取模组文件, 不提供不需 ``files`` 能力的目录枚举, 因此不支持 NeoForge 那样按目录约定发现的数据文件. 静态桥接和原生 Harmony 转发是 Platform 内部实现, 不推荐外部模组调用.

限制
====

- public API 的类型, 版本号, registry 生命周期, 接入回调时机和内存批次隔离由源码与自动测试覆盖. 本助手未启动目标游戏, 未执行游戏方法, 未部署包, 也未访问或读写存档.
- 因此本页不声称目标 build 中的 ModHelper 服务发现, OnModAssetsLoaded 的实际调度, Unity 主线程行为, 顾客目录与肖像的游戏内表现, 原生模块栏窗口, 材料消耗或保存重载已经验收. 游戏没有顾客注册 API, 顾客接入依赖游戏的 public 字段, 游戏更新后可能失效. 这些需要用户在获批的隔离 disposable test profile/save 中单独验证.
- 无引擎测试覆盖终端贡献的注册校验, 作用域, 点击行为和具名面板布局. 公开分支 ``26525552`` 和 ``open_beta`` 分支 ``26772488`` 的绑定检查覆盖编译和原生成员查找. 加载器发现外部贡献, 画面和输入仍需游戏内验证.

另见
====

- :doc:`模块栏扩展 <../digital-storage/module-bays>`
- :doc:`Probably Stolen API <index>`
- :doc:`开发工具 <../development>`
