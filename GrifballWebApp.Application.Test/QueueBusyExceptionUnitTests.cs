using GrifballWebApp.Application.Matchmaking;

namespace GrifballWebApp.Application.Test;

/// <summary>What a staff action that couldn't take the queue's lock in time says (<see cref="QueueBusyException"/>).</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class QueueBusyExceptionUnitTests
{
    [Test]
    public void Each_Constructor_KeepsItsMessage_AndTheDefaultIsTheReply()
    {
        var inner = new TimeoutException("held");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(new QueueBusyException().Message, Is.EqualTo(QueueBusyException.Reply));
            Assert.That(new QueueBusyException("Busy").Message, Is.EqualTo("Busy"));
            Assert.That(new QueueBusyException("Busy", inner).InnerException, Is.SameAs(inner));
        }
    }
}
