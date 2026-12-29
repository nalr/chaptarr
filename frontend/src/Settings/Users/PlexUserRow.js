import PropTypes from 'prop-types';
import React, { useCallback } from 'react';
import Label from 'Components/Label';
import Button from 'Components/Link/Button';
import RelativeDateCellConnector from 'Components/Table/Cells/RelativeDateCellConnector';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import TableRow from 'Components/Table/TableRow';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';

function getStatus(status) {
  switch (status) {
    case 'approved':
      return { kind: kinds.SUCCESS, label: translate('PlexUsersApproved') };
    case 'blocked':
      return { kind: kinds.DANGER, label: translate('PlexUsersBlocked') };
    default:
      return { kind: kinds.WARNING, label: translate('PlexUsersPending') };
  }
}

function PlexUserRow(props) {
  const {
    id,
    name,
    email,
    status,
    role,
    requestedAt,
    lastSignIn,
    isUpdating,
    onApprovePress,
    onBlockPress,
    onRolePress,
    onRemovePress
  } = props;

  const { kind, label } = getStatus(status);

  const handleApprovePress = useCallback(() => {
    onApprovePress(id);
  }, [id, onApprovePress]);

  const handleBlockPress = useCallback(() => {
    onBlockPress(id);
  }, [id, onBlockPress]);

  const handleRolePress = useCallback(() => {
    onRolePress(id, role === 'admin' ? 'makelimited' : 'makeadmin');
  }, [id, role, onRolePress]);

  const handleRemovePress = useCallback(() => {
    onRemovePress(id);
  }, [id, onRemovePress]);

  return (
    <TableRow>
      <TableRowCell>{name}</TableRowCell>
      <TableRowCell>{email}</TableRowCell>

      <TableRowCell>
        <Label kind={kind}>{label}</Label>
      </TableRowCell>

      <TableRowCell>
        {role === 'admin' ? translate('PlexUsersAdmin') : translate('PlexUsersLimited')}
      </TableRowCell>

      <RelativeDateCellConnector date={requestedAt} />
      <RelativeDateCellConnector date={lastSignIn} />

      <TableRowCell>
        {
          status === 'approved' ?
            null :
            <Button
              kind={kinds.SUCCESS}
              isDisabled={isUpdating}
              onPress={handleApprovePress}
            >
              {translate('PlexUsersApprove')}
            </Button>
        }

        {
          status === 'approved' ?
            <Button
              isDisabled={isUpdating}
              onPress={handleRolePress}
            >
              {role === 'admin' ? translate('PlexUsersMakeLimited') : translate('PlexUsersMakeAdmin')}
            </Button> :
            null
        }

        {
          status === 'blocked' ?
            null :
            <Button
              isDisabled={isUpdating}
              onPress={handleBlockPress}
            >
              {translate('PlexUsersBlock')}
            </Button>
        }

        <Button
          kind={kinds.DANGER}
          isDisabled={isUpdating}
          onPress={handleRemovePress}
        >
          {translate('Remove')}
        </Button>
      </TableRowCell>
    </TableRow>
  );
}

PlexUserRow.propTypes = {
  id: PropTypes.number.isRequired,
  name: PropTypes.string,
  email: PropTypes.string,
  status: PropTypes.string.isRequired,
  role: PropTypes.string.isRequired,
  requestedAt: PropTypes.string,
  lastSignIn: PropTypes.string,
  isUpdating: PropTypes.bool.isRequired,
  onApprovePress: PropTypes.func.isRequired,
  onBlockPress: PropTypes.func.isRequired,
  onRolePress: PropTypes.func.isRequired,
  onRemovePress: PropTypes.func.isRequired
};

export default PlexUserRow;
