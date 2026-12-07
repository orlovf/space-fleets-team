namespace SpaceFleets.Contracts;

public interface IParticipationConfirmationSink
{
    void Submit(ParticipationConfirmation confirmation);
}
