namespace PlainCEETimer.Modules;

public interface IHashCodeBuilder
{
    void Add<T>(T obj);

    int Combine();
}
