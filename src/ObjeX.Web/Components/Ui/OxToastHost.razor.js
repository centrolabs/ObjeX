// The bar's animation is the timer; when it ends, the toast it belongs to expires. Blazor maps no animation events.
export function watch(host, dotnet) {
    const onEnd = e => {
        const id = e.target.dataset?.toast;
        if (id) dotnet.invokeMethodAsync('Expire', Number(id));
    };
    host.addEventListener('animationend', onEnd);
    return { stop: () => host.removeEventListener('animationend', onEnd) };
}
