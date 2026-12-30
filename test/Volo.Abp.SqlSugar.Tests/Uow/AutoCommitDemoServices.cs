using System;
using System.Threading.Tasks;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace Volo.Abp.SqlSugar.Uow;

/// <summary>
/// 嵌套场景的内层服务：自己的 [UnitOfWork] 方法正常返回时不应提交外层事务。
/// </summary>
public class AutoCommitInnerService : ITransientDependency, IUnitOfWorkEnabled
{
    private readonly IRepository<TestEntity, Guid> _repository;

    public AutoCommitInnerService(IRepository<TestEntity, Guid> repository)
    {
        _repository = repository;
    }

    [UnitOfWork]
    public virtual async Task<Guid> InsertAsync(string name)
    {
        var entity = new TestEntity { Name = name };
        await _repository.InsertAsync(entity);

        // 不调用 CompleteAsync：内层 UOW（REQUIRED）只是加入外层事务，不做提交。
        return entity.Id;
    }
}

/// <summary>
/// 自动提交演示服务：所有方法都不显式调用 IUnitOfWork.CompleteAsync，
/// 是否提交完全交给 ABP 的 UnitOfWorkInterceptor（[UnitOfWork] 拦截器）。
/// </summary>
public class AutoCommitDemoService : ITransientDependency, IUnitOfWorkEnabled
{
    private readonly IRepository<TestEntity, Guid> _repository;
    private readonly IRepository<SecondTestEntity, Guid> _secondRepository;
    private readonly AutoCommitInnerService _innerService;

    public AutoCommitDemoService(
        IRepository<TestEntity, Guid> repository,
        IRepository<SecondTestEntity, Guid> secondRepository,
        AutoCommitInnerService innerService
    )
    {
        _repository = repository;
        _secondRepository = secondRepository;
        _innerService = innerService;
    }

    /// <summary>
    /// 场景 1：插入后立刻用「另一个数据库连接」探测行数。
    /// 用于区分「SQL 已执行」与「事务已提交」两个时刻：
    /// 方法返回前（事务未提交）独立连接应读不到，方法返回后（拦截器自动提交）应读到。
    /// </summary>
    [UnitOfWork]
    public virtual async Task<long> InsertAndProbeBeforeReturnAsync(
        string name,
        Func<Task<long>> independentConnectionCountProbe
    )
    {
        await _repository.InsertAsync(new TestEntity { Name = name });

        // 方法体内没有任何 Complete 调用；探测发生在拦截器自动提交之前。
        return await independentConnectionCountProbe();
    }

    /// <summary>场景 2：正常返回即自动提交（无探测，最简单形态）。</summary>
    [UnitOfWork]
    public virtual async Task<Guid> InsertHostEntityAsync(string name)
    {
        var entity = new TestEntity { Name = name };
        await _repository.InsertAsync(entity);
        return entity.Id;
    }

    /// <summary>场景 3：方法抛异常，拦截器不应提交，事务应整体回滚。</summary>
    [UnitOfWork]
    public virtual async Task InsertThenThrowAsync(string name)
    {
        await _repository.InsertAsync(new TestEntity { Name = name });
        throw new InvalidOperationException("模拟业务异常：不应自动提交。");
    }

    /// <summary>场景 4：同一 UOW 内写两个上下文，正常返回后应一起自动提交。</summary>
    [UnitOfWork]
    public virtual async Task InsertIntoTwoContextsAsync(string name)
    {
        await _repository.InsertAsync(new TestEntity { Name = name });
        await _secondRepository.InsertAsync(new SecondTestEntity { Name = name });
    }

    /// <summary>场景 5：同一 UOW 内写两个上下文后异常，两个上下文都应回滚。</summary>
    [UnitOfWork]
    public virtual async Task InsertIntoTwoContextsThenThrowAsync(string name)
    {
        await _repository.InsertAsync(new TestEntity { Name = name });
        await _secondRepository.InsertAsync(new SecondTestEntity { Name = name });
        throw new InvalidOperationException("模拟业务异常：两个上下文都应回滚。");
    }

    /// <summary>场景 6：嵌套 UOW，只有最外层方法正常返回时才自动提交。</summary>
    [UnitOfWork]
    public virtual async Task InsertWithNestedServiceAsync(string outerName, string innerName)
    {
        await _repository.InsertAsync(new TestEntity { Name = outerName });

        // 内层服务的 [UnitOfWork] 方法正常返回，但事务此时仍不能提交。
        await _innerService.InsertAsync(innerName);
    }
}
