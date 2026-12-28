using System.Net;
using System.Text;

namespace SistemaAlertaCapital.Tests;

/// <summary>
/// HttpMessageHandler falso para testar SugestaoPromocaoService em memória,
/// sem acesso à internet e contabilizando as chamadas HTTP realizadas.
/// </summary>
public sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpResponseMessage>> _respostas = new();

    public int QuantidadeChamadas { get; private set; }

    public void Enfileirar(HttpStatusCode status, string conteudo, string contentType = "application/json")
    {
        _respostas.Enqueue(() => new HttpResponseMessage(status)
        {
            Content = new StringContent(conteudo, Encoding.UTF8, contentType)
        });
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        QuantidadeChamadas++;

        if (_respostas.Count == 0)
        {
            throw new InvalidOperationException("Nenhuma resposta configurada no FakeHttpMessageHandler.");
        }

        return Task.FromResult(_respostas.Dequeue()());
    }
}
