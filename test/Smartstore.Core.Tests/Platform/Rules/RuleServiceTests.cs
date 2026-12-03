using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Moq;
using NUnit.Framework;
using Smartstore.Core.Rules;
using Smartstore.Core.Rules.Rendering;

namespace Smartstore.Core.Tests.Rules;

[TestFixture]
public class RuleServiceTests : ServiceTestBase
{
    [Test]
    public async Task Retains_incomplete_rule_in_expression_group()
    {
        var rule = new RuleEntity
        {
            RuleType = "ShippingCountry",
            Operator = RuleOperator.In,
            Value = null
        };
        var expression = new RuleExpression();
        var ruleSet = new RuleSetEntity { Scope = RuleScope.Customer };
        ruleSet.Rules.Add(rule);

        var visitor = new Mock<IRuleVisitor>();
        visitor.SetupGet(x => x.Scope).Returns(ruleSet.Scope);
        visitor.Setup(x => x.VisitRuleSet(ruleSet)).Returns(new RuleExpressionGroup());
        visitor.Setup(x => x.VisitRuleAsync(rule)).ReturnsAsync(expression);

        var service = new RuleService(
            DbContext,
            Mock.Of<IWorkContext>(),
            new Lazy<IEnumerable<IRuleOptionsProvider>>(() => []));

        var result = await service.CreateExpressionGroupAsync(ruleSet, visitor.Object, true);

        Assert.That(result.Expressions.Single(), Is.SameAs(expression));
    }
}
