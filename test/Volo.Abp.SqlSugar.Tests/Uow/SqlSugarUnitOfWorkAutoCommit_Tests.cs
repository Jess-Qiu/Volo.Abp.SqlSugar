using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Volo.Abp.Uow;
using Xunit;

namespace Volo.Abp.SqlSugar.Uow;

/// <summary>
/// 测试主题：基于 ABP 的 UnitOfWork 拦截机制（[UnitOfWork]），在**全程不显式调用
/// IUnitOfWork.CompleteAsync** 的前提下，验证「正常流程执行完成后事务是否自动提交」。
///
/// 统一执行步骤：
///   1) 通过 DI 解析带 [UnitOfWork] 的演示服务（AutoCommitDemoService，含 IUnitOfWorkEnabled + virtual 方法，
///      与 example/Volo.Abp.SqlSugar.Example 中的用法一致）；
///   2) 调用服务方法，方法体内只做仓储写入，不做任何 Complete/Commit；
///   3) 用「独立 Sqlite 连接」（CreateIndependentClient，不经过 ABP UOW）统计表行数。
///
/// 提交是否发生的判断依据（由硬到软）：
///   A. 独立连接可见性：另一个数据库连接能读到数据 ⇒ 事务已提交（Sqlite 文件库下未提交数据对其他连接不可见）；
///   B. 时间差探针：方法返回前（拦截器尚未自动提交）独立连接读不到，方法返回后能读到
///      ⇒ 证明提交发生在「拦截器完成时」而不是「SQL 执行时」；
///   C. UOW 状态：方法返回后 IUnitOfWorkManager.Current 已为 null（当前 UOW 已结束）；
///   D. 对照组：手动 IUnitOfWorkManager.Begin 后不 Complete 直接 Dispose，独立连接读不到数据
///      ⇒ 证明自动提交来自 [UnitOfWork] 拦截器，而不是 SqlSugar 的自动提交行为。
/// </summary>
public class SqlSugarUnitOfWorkAutoCommit_Tests : SqlSugarTestBase
{
    private readonly AutoCommitDemoService _service;
    private readonly IUnitOfWorkManager _unitOfWorkManager;

    public SqlSugarUnitOfWorkAutoCommit_Tests()
    {
        _service = GetRequiredService<AutoCommitDemoService>();
        _unitOfWorkManager = GetRequiredService<IUnitOfWorkManager>();
    }

    private async Task<long> CountTestEntitiesAsync()
    {
        using var client = CreateIndependentClient();
        return await client.Queryable<TestEntity>().CountAsync();
    }

    private async Task<long> CountSecondEntitiesAsync()
    {
        using var client = CreateIndependentClient();
        return await client.Queryable<SecondTestEntity>().CountAsync();
    }

    /// <summary>
    /// 场景 1（核心）：正常返回 ⇒ 自动提交，且提交发生在拦截器完成时而非 SQL 执行时。
    /// 步骤：InsertAndProbeBeforeReturnAsync 内插入实体后立即用独立连接计数；
    /// 预期：方法内探针 = 0（未提交），方法返回后独立连接 = 1（已自动提交），Current UOW 已结束。
    /// </summary>
    [Fact]
    public async Task Should_Auto_Commit_On_Normal_Return_And_Commit_Time_Is_After_Method()
    {
        // 方法返回前：SQL 已执行但事务未提交，独立连接应读不到。
        var countInsideMethod = await _service.InsertAndProbeBeforeReturnAsync(
            "自动提交-探针",
            CountTestEntitiesAsync
        );

        // 方法返回后：拦截器已自动提交，独立连接应读到。
        var countAfterReturn = await CountTestEntitiesAsync();

        countInsideMethod.ShouldBe(0, "方法返回前事务尚未提交，独立连接不应看到未提交数据");
        countAfterReturn.ShouldBe(1, "正常返回后应由 [UnitOfWork] 拦截器自动提交");
        _unitOfWorkManager.Current.ShouldBeNull("方法返回后当前工作单元应已结束");
    }

    /// <summary>
    /// 场景 2：最简单的正常流程 ⇒ 自动提交。
    /// 预期：InsertHostEntityAsync 未写任何 Complete，返回后独立连接可查到该行。
    /// </summary>
    [Fact]
    public async Task Should_Auto_Commit_Simple_Insert_Without_Any_Commit_Call()
    {
        var id = await _service.InsertHostEntityAsync("自动提交-普通插入");

        id.ShouldNotBe(Guid.Empty);
        (await CountTestEntitiesAsync()).ShouldBe(1);
        _unitOfWorkManager.Current.ShouldBeNull();
    }

    /// <summary>
    /// 场景 3：异常流程 ⇒ 不提交（回滚）。
    /// 预期：方法抛 InvalidOperationException，独立连接查不到任何数据。
    /// </summary>
    [Fact]
    public async Task Should_Not_Commit_When_Method_Throws()
    {
        await Should.ThrowAsync<InvalidOperationException>(() =>
            _service.InsertThenThrowAsync("自动提交-异常回滚")
        );

        (await CountTestEntitiesAsync()).ShouldBe(0, "异常路径不应自动提交");
    }

    /// <summary>
    /// 场景 4（对照组）：手动 Begin 的 UOW 不 Complete 直接 Dispose ⇒ 不提交。
    /// 用于证明场景 1/2 的提交来自 [UnitOfWork] 拦截器，而非 SqlSugar 自行提交。
    /// </summary>
    [Fact]
    public async Task Should_Not_Commit_When_Manual_Uow_Disposed_Without_Complete()
    {
        using (_unitOfWorkManager.Begin(requiresNew: true, isTransactional: true))
        {
            var repository = GetRequiredService<Volo.Abp.Domain.Repositories.IRepository<
                TestEntity,
                Guid
            >>();
            await repository.InsertAsync(new TestEntity { Name = "对照组-手动UOW不提交" });

            // 故意不调用 CompleteAsync，直接离开 using（Dispose）。
        }

        (await CountTestEntitiesAsync()).ShouldBe(0, "未 Complete 的手动 UOW 在 Dispose 时应回滚");
    }

    /// <summary>
    /// 场景 5：嵌套 UOW ⇒ 内层正常返回不提交，最外层正常返回才提交。
    /// 预期：InsertWithNestedServiceAsync 返回后，独立连接能同时查到外层与内层写入的两行。
    /// </summary>
    [Fact]
    public async Task Should_Commit_Only_When_Outermost_Uow_Completes()
    {
        await _service.InsertWithNestedServiceAsync("外层写入", "内层写入");

        (await CountTestEntitiesAsync()).ShouldBe(2, "嵌套 UOW 应随最外层返回一起自动提交");
        _unitOfWorkManager.Current.ShouldBeNull();
    }

    /// <summary>
    /// 场景 6：同一 UOW 写两个上下文 ⇒ 正常返回一起自动提交；异常则两个上下文同时回滚。
    /// 判断依据：独立连接分别统计两张表。
    /// </summary>
    [Fact]
    public async Task Should_Auto_Commit_Two_Contexts_Together_And_Rollback_Together_On_Error()
    {
        await _service.InsertIntoTwoContextsAsync("跨上下文-正常");
        (await CountTestEntitiesAsync()).ShouldBe(1);
        (await CountSecondEntitiesAsync()).ShouldBe(1);

        await Should.ThrowAsync<InvalidOperationException>(() =>
            _service.InsertIntoTwoContextsThenThrowAsync("跨上下文-异常")
        );
        (await CountTestEntitiesAsync()).ShouldBe(1, "异常用例的主上下文写入必须回滚");
        (await CountSecondEntitiesAsync()).ShouldBe(1, "异常用例的第二上下文写入必须回滚");
    }
}
