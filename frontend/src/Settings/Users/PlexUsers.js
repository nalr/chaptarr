import React, { useCallback, useEffect, useRef, useState } from 'react';
import Alert from 'Components/Alert';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import Table from 'Components/Table/Table';
import TableBody from 'Components/Table/TableBody';
import { icons, kinds } from 'Helpers/Props';
import SettingsToolbarConnector from 'Settings/SettingsToolbarConnector';
import createAjaxRequest from 'Utilities/createAjaxRequest';
import translate from 'Utilities/String/translate';
import PlexUserRow from './PlexUserRow';

const columns = [
  {
    name: 'name',
    label: () => translate('Name'),
    isVisible: true
  },
  {
    name: 'email',
    label: () => translate('Email'),
    isVisible: true
  },
  {
    name: 'status',
    label: () => translate('Status'),
    isVisible: true
  },
  {
    name: 'role',
    label: () => translate('PlexUsersRole'),
    isVisible: true
  },
  {
    name: 'requestedAt',
    label: () => translate('RequestedAt'),
    isVisible: true
  },
  {
    name: 'lastSignIn',
    label: () => translate('PlexUsersLastSignIn'),
    isVisible: true
  },
  {
    name: 'actions',
    isVisible: true
  }
];

function PlexUsers() {
  const [data, setData] = useState(null);
  const [isLoading, setIsLoading] = useState(true);
  const [loadFailed, setLoadFailed] = useState(false);
  const [updateFailed, setUpdateFailed] = useState(false);
  const [isUpdating, setIsUpdating] = useState(false);
  const [userToRemove, setUserToRemove] = useState(null);
  const abortLoad = useRef(null);
  const isMounted = useRef(true);

  const load = useCallback(() => {
    if (abortLoad.current) {
      abortLoad.current();
    }

    setIsLoading(true);

    const { request, abortRequest } = createAjaxRequest({
      url: '/plexuser',
      method: 'GET',
      dataType: 'json'
    });

    abortLoad.current = abortRequest;

    request.done((response) => {
      setData(response);
      setLoadFailed(false);
      setIsLoading(false);
    });

    request.fail((xhr) => {
      if (!xhr.aborted) {
        setLoadFailed(true);
        setIsLoading(false);
      }
    });
  }, []);

  useEffect(() => {
    isMounted.current = true;
    load();

    return () => {
      isMounted.current = false;
      abortLoad.current();
    };
  }, [load]);

  const update = useCallback((url, method) => {
    setIsUpdating(true);
    setUpdateFailed(false);

    const { request } = createAjaxRequest({ url, method, dataType: 'json' });

    request.fail(() => {
      if (isMounted.current) {
        setUpdateFailed(true);
      }
    });

    // Reload after a failure too: another tab may have changed the list.
    request.always(() => {
      if (isMounted.current) {
        setIsUpdating(false);
        load();
      }
    });
  }, [load]);

  const onApprovePress = useCallback((id) => {
    update(`/plexuser/${id}/approve`, 'POST');
  }, [update]);

  const onBlockPress = useCallback((id) => {
    update(`/plexuser/${id}/block`, 'POST');
  }, [update]);

  const onRolePress = useCallback((id, action) => {
    update(`/plexuser/${id}/${action}`, 'POST');
  }, [update]);

  const onRemovePress = useCallback((id) => {
    setUserToRemove(data.users.find((user) => user.id === id));
  }, [data]);

  const onRemoveModalClose = useCallback(() => {
    setUserToRemove(null);
  }, []);

  const onConfirmRemove = useCallback(() => {
    update(`/plexuser/${userToRemove.id}`, 'DELETE');
    setUserToRemove(null);
  }, [update, userToRemove]);

  const users = data ? data.users : [];

  return (
    <PageContent title={translate('PlexUsers')}>
      <SettingsToolbarConnector
        showSave={false}
        additionalButtons={
          <PageToolbarButton
            label={translate('Refresh')}
            iconName={icons.REFRESH}
            isSpinning={isLoading}
            onPress={load}
          />
        }
      />

      <PageContentBody>
        {
          isLoading && !data ?
            <LoadingIndicator /> :
            null
        }

        {
          loadFailed ?
            <Alert kind={kinds.DANGER}>
              {translate('PlexUsersLoadError')}
            </Alert> :
            null
        }

        {
          updateFailed ?
            <Alert kind={kinds.DANGER}>
              {translate('PlexUsersUpdateError')}
            </Alert> :
            null
        }

        {
          data && !data.plexLoginEnabled ?
            <Alert kind={kinds.INFO}>
              {translate('PlexUsersLoginDisabled')}
            </Alert> :
            null
        }

        {
          data && data.plexLoginEnabled && !data.serversKnown ?
            <Alert kind={kinds.WARNING}>
              {translate('PlexUsersServersUnknown')}
            </Alert> :
            null
        }

        {
          data ?
            <Alert kind={kinds.WARNING}>
              {translate('PlexUsersFullAccessWarning')}
            </Alert> :
            null
        }

        {
          data && data.localAccessUnrestricted ?
            <Alert kind={kinds.DANGER}>
              {translate('PlexUsersLocalAccessWarning')}
            </Alert> :
            null
        }

        {
          data && data.ownerName ?
            <div>
              {translate('PlexUsersOwner', { name: data.ownerName })}
            </div> :
            null
        }

        {
          data && !users.length ?
            <Alert kind={kinds.INFO}>
              {translate('PlexUsersEmpty')}
            </Alert> :
            null
        }

        {
          users.length ?
            <Table columns={columns}>
              <TableBody>
                {
                  users.map((user) => (
                    <PlexUserRow
                      key={user.id}
                      {...user}
                      isUpdating={isUpdating}
                      onApprovePress={onApprovePress}
                      onBlockPress={onBlockPress}
                      onRolePress={onRolePress}
                      onRemovePress={onRemovePress}
                    />
                  ))
                }
              </TableBody>
            </Table> :
            null
        }

        <ConfirmModal
          isOpen={!!userToRemove}
          kind={kinds.DANGER}
          title={translate('PlexUsersRemoveTitle')}
          message={translate('PlexUsersRemoveMessage', { name: userToRemove ? userToRemove.name : '' })}
          confirmLabel={translate('Remove')}
          onConfirm={onConfirmRemove}
          onCancel={onRemoveModalClose}
        />
      </PageContentBody>
    </PageContent>
  );
}

export default PlexUsers;
